// Swallows the key that wakes a black screen, so it doesn't reach a hidden app.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// While a screen is fully black, catches the key that wakes it if the active window is on
// that screen, so the keystroke doesn't land in an app you can't see. Shortcuts pass through.
class WakeKeyCatcher
{
    readonly Native.HookProc proc;
    IntPtr hook;
    int swallowedVk;
    uint swallowedAt;
    public Func<bool> FocusOnBlackScreen;
    public Action Swallowed;

    public WakeKeyCatcher() { proc = Callback; }

    public bool Active { get { return hook != IntPtr.Zero; } }
    // Still waiting for the swallowed key to be released (gives up after 2 s).
    public bool Busy { get { return swallowedVk != 0 && Native.Now() - swallowedAt < 2000; } }

    public void Install()
    {
        if (hook == IntPtr.Zero) hook = Native.SetWindowsHookEx(13 /*WH_KEYBOARD_LL*/, proc, Native.GetModuleHandle(null), 0);
    }

    public void Remove()
    {
        if (hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
        swallowedVk = 0;
    }

    IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int msg = wParam.ToInt32();
            int vk = Marshal.ReadInt32(lParam);
            bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
            if (swallowedVk != 0 && vk == swallowedVk)
            {
                if (up) swallowedVk = 0;
                return (IntPtr)1; // its auto-repeats and release go too
            }
            if (down && swallowedVk == 0 && !IsModifier(vk) && !ModifierHeld() && FocusOnBlackScreen())
            {
                swallowedVk = vk;
                swallowedAt = Native.Now();
                Swallowed();
                return (IntPtr)1;
            }
        }
        return Native.CallNextHookEx(hook, code, wParam, lParam);
    }

    static bool IsModifier(int vk)
    {
        return (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C
            || vk == 0x14 || vk == 0x90 || vk == 0x91;
    }

    static bool ModifierHeld() { return Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C); }
    static bool Down(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }
}
