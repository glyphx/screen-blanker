// Game controller (XInput) activity.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// Xbox-style (XInput) controllers. Windows doesn't count controller input as activity, so poll
// them. Connected controllers are cheap to read; empty slots are the slow call, so those are
// only re-checked every 2 seconds. Only changes count, so a resting controller (or a slightly
// drifting stick) can't keep a screen awake.
static class Controllers
{
    [StructLayout(LayoutKind.Sequential)]
    struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint Get14(uint index, out XState s);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern uint Get910(uint index, out XState s);

    static int api;                 // 0 = xinput1_4, 1 = xinput9_1_0, -1 = not available
    static readonly XState[] last = new XState[4];
    static readonly bool[] connected = new bool[4];
    static int polls;

    static uint GetState(uint i, out XState s)
    {
        s = new XState();
        if (api == 0) { try { return Get14(i, out s); } catch (Exception) { api = 1; } }
        if (api == 1) { try { return Get910(i, out s); } catch (Exception) { api = -1; } }
        return 1167; // ERROR_DEVICE_NOT_CONNECTED
    }

    // True if any controller was used since the last call.
    public static bool Poll()
    {
        if (api < 0) return false;
        polls++;
        bool used = false;
        for (uint i = 0; i < 4; i++)
        {
            if (!connected[i] && polls % 8 != 1) continue;
            XState s;
            if (GetState(i, out s) != 0) { connected[i] = false; continue; }
            if (!connected[i]) { connected[i] = true; used = polls > 1; } // switched on (not just found at startup)
            else if (s.Packet != last[i].Packet && Changed(last[i], s)) used = true;
            last[i] = s;
        }
        return used;
    }

    static bool Changed(XState a, XState b)
    {
        return a.Buttons != b.Buttons
            || Math.Abs(a.LT - b.LT) > 10 || Math.Abs(a.RT - b.RT) > 10
            || Math.Abs(a.LX - b.LX) > 2000 || Math.Abs(a.LY - b.LY) > 2000
            || Math.Abs(a.RX - b.RX) > 2000 || Math.Abs(a.RY - b.RY) > 2000;
    }

    public static string Describe()
    {
        var found = new List<string>();
        for (uint i = 0; i < 4; i++) { XState s; if (GetState(i, out s) == 0) found.Add("slot " + (i + 1)); }
        if (api < 0) return "XInput not available";
        return found.Count == 0 ? "none connected right now (checked every 2 s)" : "connected: " + string.Join(", ", found);
    }
}
