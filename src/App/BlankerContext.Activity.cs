// BlankerContext: noticing input, and which screen it was meant for.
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
    static uint SystemLastInput()
    {
        var l = new Native.LASTINPUTINFO();
        l.cbSize = (uint)Marshal.SizeOf(l);
        // If Windows can't say, assume someone is there: never blank on bad data.
        return Native.GetLastInputInfo(ref l) ? l.dwTime : Native.Now();
    }

    // Raw input can't see everything (an admin window in front, the lock screen, media keys).
    // Windows' own idle timer can. If Windows saw input and raw input saw nothing at all
    // around that time, count it as real activity.
    void CheckSystemInput()
    {
        int raw = input.RawCount;
        if (sysPending)
        {
            sysPending = false;
            // With mouse tracking paused, unseen input is almost certainly the mouse.
            if (raw == sysPendingRaw)
                input.Mark(input.MouseOn ? Kind.Other : Kind.Move, input.MouseOn ? "input only Windows saw" : "mouse (tracking paused)");
        }
        uint sys = SystemLastInput();
        if (sys != lastSysInput) { lastSysInput = sys; sysPending = true; sysPendingRaw = rawAtLastTick; }
        rawAtLastTick = raw;
    }

    // Which screens were just used? Mouse movement counts for the screen under the pointer once
    // it has rested there a moment (so passing through doesn't count); clicks count right away;
    // keys and controllers count for the screen holding the active window.
    void TrackUse()
    {
        string cursorKey = KeyAt(Cursor.Position);
        string focusKey = KeyOfForeground();
        if (cursorKey != null)
        {
            if (input.MoveCount != seenMove && cursorKey == lastCursorKey) Used(cursorKey);
            if (input.ClickCount != seenClick) Used(cursorKey);
        }
        if (focusKey != null && (input.KeyCount != seenKey || input.PadCount != seenPad)) Used(focusKey);
        if (input.OtherCount != seenOther)
        {
            if (cursorKey != null) Used(cursorKey);
            if (focusKey != null) Used(focusKey);
        }
        seenMove = input.MoveCount; seenClick = input.ClickCount; seenKey = input.KeyCount; seenPad = input.PadCount; seenOther = input.OtherCount;
        lastCursorKey = cursorKey;
    }

    void Used(string key)
    {
        lastUsed[key] = Native.Now();
        useCount[key] = UseCountOf(key) + 1;
    }

    int UseCountOf(string key) { int c; useCount.TryGetValue(key, out c); return c; }

    uint LastUsedOf(string key)
    {
        uint t;
        if (!lastUsed.TryGetValue(key, out t)) { t = Native.Now(); lastUsed[key] = t; }
        return t;
    }

    string KeyAt(Point p)
    {
        foreach (var m in monitors) if (m.Screen.Bounds.Contains(p)) return m.Key;
        return null;
    }

    string KeyOfForeground()
    {
        IntPtr fg = Native.GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        string dev = Screen.FromHandle(fg).DeviceName;
        var m = monitors.Find(x => x.DeviceName == dev);
        return m == null ? null : m.Key;
    }
}
