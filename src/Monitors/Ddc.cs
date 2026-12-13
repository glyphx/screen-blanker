// Low-level DDC/CI commands (talking to the monitor over the video cable).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// Monitor control over DDC/CI: power (VCP code D6) and input source (VCP 60). Each call takes
// tens to hundreds of milliseconds, so it never runs on the UI thread.
static class Ddc
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PHYSICAL_MONITOR { public IntPtr Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description; }
    delegate bool MonitorEnumProc(IntPtr hmon, IntPtr hdc, IntPtr rect, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MONITORINFOEX
    {
        public int cbSize; public int l1, t1, r1, b1, l2, t2, r2, b2; public int flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFOEX mi);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hmon, out uint count);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hmon, uint count, [Out] PHYSICAL_MONITOR[] mons);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] mons);
    [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h, byte code, uint value);
    [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr type, out uint current, out uint max);
    [DllImport("dxva2.dll")] static extern bool GetCapabilitiesStringLength(IntPtr h, out uint len);
    [DllImport("dxva2.dll", CharSet = CharSet.Ansi)] static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h, StringBuilder caps, uint len);

    public const byte PowerMode = 0xD6, InputSource = 0x60, Brightness = 0x10;

    // Found fresh each time by Windows display name (\\.\DISPLAY3): positions shift when another
    // screen is disconnected, so a remembered position could point at the wrong monitor.
    static IntPtr MonitorNamed(string device)
    {
        IntPtr found = IntPtr.Zero;
        MonitorEnumProc cb = (h, dc, r, d) =>
        {
            var mi = new MONITORINFOEX();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFOEX));
            if (GetMonitorInfo(h, ref mi) && mi.device == device) { found = h; return false; }
            return true;
        };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return found;
    }

    static bool With(string device, Func<IntPtr, bool> action)
    {
        IntPtr hmon = MonitorNamed(device);
        uint n;
        if (hmon == IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, out n) || n == 0) return false;
        var mons = new PHYSICAL_MONITOR[n];
        if (!GetPhysicalMonitorsFromHMONITOR(hmon, n, mons)) return false;
        try
        {
            bool ok = false;
            foreach (var m in mons) ok |= action(m.Handle);
            return ok;
        }
        finally { DestroyPhysicalMonitors(n, mons); }
    }

    public static bool Set(string device, byte code, uint value)
    {
        try { return With(device, h => SetVCPFeature(h, code, value)); } catch { return false; }
    }

    public static bool Get(string device, byte code, out uint value)
    {
        uint result = 0;
        bool ok = false;
        try
        {
            ok = With(device, h =>
            {
                uint cur, max;
                if (!GetVCPFeatureAndVCPFeatureReply(h, code, IntPtr.Zero, out cur, out max)) return false;
                result = cur;
                return true;
            });
        }
        catch { }
        value = result;
        return ok;
    }

    // The monitor's capabilities string, or null if it didn't send one.
    public static string Capabilities(string device)
    {
        string result = null;
        try
        {
            With(device, h =>
            {
                uint len;
                if (!GetCapabilitiesStringLength(h, out len) || len == 0) return false;
                var sb = new StringBuilder((int)len);
                if (!CapabilitiesRequestAndCapabilitiesReply(h, sb, len)) return false;
                result = sb.ToString();
                return true;
            });
        }
        catch { }
        return result;
    }

    // The values a capabilities string lists for one code, e.g. "D6(01 05)" gives 1 and 5.
    public static List<int> Listed(string caps, string code)
    {
        var list = new List<int>();
        if (caps == null) return list;
        var m = System.Text.RegularExpressions.Regex.Match(caps, @"\b" + code + @"\(([0-9A-Fa-f ]*)\)");
        if (!m.Success) return list;
        foreach (var t in m.Groups[1].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int v;
            if (int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out v)) list.Add(v);
        }
        return list;
    }

    // Monitors take a few seconds to answer after waking (a VG248 took 3-4 s and refused commands
    // meanwhile), so re-send "on" every 2 s for up to 8 s. Some monitors (the XG32UCWG) report "on"
    // no matter what, so "on" is always sent at least twice before a reading counts.
    public static bool PowerOnVerified(string device)
    {
        var sw = Stopwatch.StartNew();
        long nextSend = 0;
        int sends = 0;
        while (sw.ElapsedMilliseconds < 8000)
        {
            if (sw.ElapsedMilliseconds >= nextSend) { Set(device, PowerMode, 1); sends++; nextSend = sw.ElapsedMilliseconds + (sends == 1 ? 1500 : 2000); }
            System.Threading.Thread.Sleep(500);
            uint mode;
            if (sends >= 2 && Get(device, PowerMode, out mode) && mode == 1) return true;
        }
        return false;
    }

    // Switch input and wait until the monitor reports it (up to 10 s, re-sending every 2 s).
    public static bool SwitchInput(string device, int input)
    {
        var sw = Stopwatch.StartNew();
        long nextSend = 0;
        while (sw.ElapsedMilliseconds < 10000)
        {
            if (sw.ElapsedMilliseconds >= nextSend) { Set(device, InputSource, (uint)input); nextSend = sw.ElapsedMilliseconds + 2000; }
            System.Threading.Thread.Sleep(500);
            uint now;
            if (Get(device, InputSource, out now) && (int)(now & 0xFF) == input) return true;
        }
        return false;
    }

    public static string InputName(int v)
    {
        switch (v)
        {
            case 0x01: return "VGA 1";
            case 0x02: return "VGA 2";
            case 0x03: return "DVI 1";
            case 0x04: return "DVI 2";
            case 0x0F: return "DisplayPort 1";
            case 0x10: return "DisplayPort 2";
            case 0x11: return "HDMI 1";
            case 0x12: return "HDMI 2";
            default: return "input 0x" + v.ToString("X2");
        }
    }
}
