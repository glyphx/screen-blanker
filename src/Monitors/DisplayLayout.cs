// Disconnecting a monitor from the Windows layout and putting the layout back.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// The Windows display layout, for disconnecting one monitor (it then goes into its own standby)
// and putting everything back. Changes aren't saved to Windows' display database, so a reboot or
// Win+P also brings the normal layout back.
class DisplayLayout
{
    [StructLayout(LayoutKind.Sequential)]
    struct PATH // DISPLAYCONFIG_PATH_INFO, 72 bytes
    {
        public uint srcAdapterLow; public int srcAdapterHigh; public uint srcId; public uint srcModeIdx; public uint srcStatus;
        public uint tgtAdapterLow; public int tgtAdapterHigh; public uint tgtId; public uint tgtModeIdx; public uint tech;
        public uint rotation; public uint scaling; public uint refreshNum; public uint refreshDen; public uint scanline;
        public int targetAvailable; public uint tgtStatus; public uint flags;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MODE // DISPLAYCONFIG_MODE_INFO, 64 bytes; for a source mode u0..u4 are width, height, format, x, y
    {
        public uint infoType; public uint id; public uint adapterLow; public int adapterHigh;
        public uint u0, u1, u2, u3, u4, u5, u6, u7, u8, u9, u10, u11;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SOURCE_NAME
    {
        public uint type; public uint size; public uint adapterLow; public int adapterHigh; public uint id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
    }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH[] paths, ref uint numModes, [Out] MODE[] modes, IntPtr topologyId);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint numPaths, [In] PATH[] paths, uint numModes, [In] MODE[] modes, uint flags);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref SOURCE_NAME req);

    const uint QDC_ONLY_ACTIVE_PATHS = 2, SDC_APPLY = 0x80, SDC_VALIDATE = 0x40, SDC_USE_SUPPLIED = 0x20,
               SDC_ALLOW_CHANGES = 0x400, SDC_USE_DATABASE_CURRENT = 0xF, NONE = 0xFFFFFFFF;

    PATH[] paths; MODE[] modes;               // the layout as captured
    PATH[] withoutPaths; MODE[] withoutModes; // the same layout minus one monitor

    public static DisplayLayout Capture()
    {
        uint np, nm;
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out nm) != 0) return null;
        var l = new DisplayLayout();
        l.paths = new PATH[np];
        l.modes = new MODE[nm];
        if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, l.paths, ref nm, l.modes, IntPtr.Zero) != 0) return null;
        Array.Resize(ref l.paths, (int)np);
        Array.Resize(ref l.modes, (int)nm);
        return l;
    }

    static string NameOf(PATH p)
    {
        var s = new SOURCE_NAME();
        s.type = 1; // DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME
        s.size = (uint)Marshal.SizeOf(typeof(SOURCE_NAME));
        s.adapterLow = p.srcAdapterLow; s.adapterHigh = p.srcAdapterHigh; s.id = p.srcId;
        return DisplayConfigGetDeviceInfo(ref s) == 0 ? s.name : "?";
    }

    // Work out the layout without one monitor: close the gap it leaves, and if it was the main
    // display (at 0,0) the nearest one becomes main. Windows checks it before anything changes.
    public string PrepareWithout(string device)
    {
        int t = -1;
        for (int i = 0; i < paths.Length; i++) if (NameOf(paths[i]) == device) t = i;
        if (t < 0) return "it isn't an active display";
        if (paths.Length < 2) return "it's the only display";
        var tm = modes[paths[t].srcModeIdx];
        int tx = (int)tm.u3, tw = (int)tm.u0;

        var keep = new List<PATH>();
        var kept = new List<MODE>();
        var map = new Dictionary<uint, uint>();
        for (int i = 0; i < paths.Length; i++)
        {
            if (i == t) continue;
            var p = paths[i];
            p.srcModeIdx = Remap(p.srcModeIdx, map, kept);
            p.tgtModeIdx = Remap(p.tgtModeIdx, map, kept);
            keep.Add(p);
        }
        var arr = kept.ToArray();
        for (int i = 0; i < arr.Length; i++)
            if (arr[i].infoType == 1 && (int)arr[i].u3 >= tx + tw) arr[i].u3 = (uint)((int)arr[i].u3 - tw); // into the gap
        bool hasOrigin = false;
        foreach (var m in arr) if (m.infoType == 1 && m.u3 == 0 && m.u4 == 0) hasOrigin = true;
        if (!hasOrigin)
        {
            int best = -1;
            long bestD = long.MaxValue;
            for (int i = 0; i < arr.Length; i++)
                if (arr[i].infoType == 1)
                {
                    long d = Math.Abs((long)(int)arr[i].u3) + Math.Abs((long)(int)arr[i].u4);
                    if (d < bestD) { bestD = d; best = i; }
                }
            int dx = (int)arr[best].u3, dy = (int)arr[best].u4;
            for (int i = 0; i < arr.Length; i++)
                if (arr[i].infoType == 1) { arr[i].u3 = (uint)((int)arr[i].u3 - dx); arr[i].u4 = (uint)((int)arr[i].u4 - dy); }
        }
        withoutPaths = keep.ToArray();
        withoutModes = arr;
        int r = SetDisplayConfig((uint)withoutPaths.Length, withoutPaths, (uint)withoutModes.Length, withoutModes,
                                 SDC_VALIDATE | SDC_USE_SUPPLIED | SDC_ALLOW_CHANGES);
        return r == 0 ? null : "Windows rejected the layout without it (error " + r + ")";
    }

    uint Remap(uint idx, Dictionary<uint, uint> map, List<MODE> kept)
    {
        if (idx == NONE) return NONE;
        uint n;
        if (!map.TryGetValue(idx, out n)) { n = (uint)kept.Count; kept.Add(modes[idx]); map[idx] = n; }
        return n;
    }

    public int ApplyWithout()
    {
        return SetDisplayConfig((uint)withoutPaths.Length, withoutPaths, (uint)withoutModes.Length, withoutModes,
                                SDC_APPLY | SDC_USE_SUPPLIED | SDC_ALLOW_CHANGES);
    }

    // Put the captured layout back exactly; if Windows refuses, use its saved layout instead.
    public string Restore()
    {
        int r = SetDisplayConfig((uint)paths.Length, paths, (uint)modes.Length, modes, SDC_APPLY | SDC_USE_SUPPLIED | SDC_ALLOW_CHANGES);
        return r == 0 ? "previous layout restored" : "exact restore failed (error " + r + "); " + RestoreSaved();
    }

    public static string RestoreSaved()
    {
        int r = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_USE_DATABASE_CURRENT);
        return r == 0 ? "Windows' saved layout applied" : "Windows' saved layout failed (error " + r + ")";
    }
}
