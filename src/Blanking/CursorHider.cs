// Hides the mouse pointer system-wide while it rests on a black screen.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

static class CursorHider
{
    static readonly uint[] Ids = { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651, 32671, 32672 };
    static volatile bool hidden;
    public static bool Hidden { get { return hidden; } }

    public static IntPtr NewBlankCursor()
    {
        var and = new byte[32 * 32 / 8];
        for (int i = 0; i < and.Length; i++) and[i] = 0xFF; // AND all 1s + XOR all 0s = transparent
        return Native.CreateCursor(IntPtr.Zero, 0, 0, 32, 32, and, new byte[32 * 32 / 8]);
    }

    // Swap every system pointer for a transparent one; works whichever window owns the cursor.
    public static void Hide()
    {
        if (hidden) return;
        hidden = true;
        foreach (uint id in Ids) Native.SetSystemCursor(NewBlankCursor(), id);
    }

    // Reload the user's pointer scheme. Safe to call any time, from any thread.
    public static void Restore()
    {
        Native.SystemParametersInfo(0x57 /*SPI_SETCURSORS*/, 0, IntPtr.Zero, 0);
        hidden = false;
    }
}
