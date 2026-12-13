// Lists connected monitors and reads their identity (EDID model, serial, name) from Windows.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

static class Monitors
{
    public static List<MonitorInfo> GetAll()
    {
        var list = new List<MonitorInfo>();
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var m = new MonitorInfo();
            m.Screen = screens[i];
            m.Number = i + 1;
            m.DeviceName = screens[i].DeviceName;
            try { Fill(m); } catch { }
            list.Add(m);
        }
        // A serial only identifies a monitor if no other connected monitor reports the same one.
        var count = new Dictionary<string, int>();
        foreach (var m in list)
            if (m.EdidKey != null) { int c; count.TryGetValue(m.EdidKey, out c); count[m.EdidKey] = c + 1; }
        foreach (var m in list)
            if (m.EdidKey != null && count[m.EdidKey] > 1) m.EdidKey = null;
        return list;
    }

    static void Fill(MonitorInfo m)
    {
        var dd = new Native.DISPLAY_DEVICE();
        dd.cb = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE));
        for (uint j = 0; Native.EnumDisplayDevices(m.DeviceName, j, ref dd, 1 /*EDD_GET_DEVICE_INTERFACE_NAME*/); j++)
        {
            bool active = (dd.StateFlags & 1) != 0;
            if (m.Path == null || active) m.Path = dd.DeviceID;
            if (active) break;
        }
        if (string.IsNullOrEmpty(m.Path)) { m.Path = null; return; }

        // \\?\DISPLAY#AUS32F6#5&29ba8db2&0&UID4352#{guid} -> HKLM\...\Enum\DISPLAY\AUS32F6\5&29ba8db2&0&UID4352
        string[] p = m.Path.Split('#');
        if (p.Length < 3) return;
        using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" + p[1] + @"\" + p[2] + @"\Device Parameters"))
        {
            byte[] edid = k == null ? null : k.GetValue("EDID") as byte[];
            if (edid == null || edid.Length < 128) return;
            string serial = null;
            for (int d = 54; d <= 108; d += 18)
            {
                if (edid[d] != 0 || edid[d + 1] != 0 || edid[d + 2] != 0) continue; // timing block, not text
                if (edid[d + 3] == 0xFF) serial = Text(edid, d + 5);
                else if (edid[d + 3] == 0xFC) m.Name = Text(edid, d + 5);
            }
            // Maker + serial, not model code: some monitors report a different model code per input or mode.
            string maker = p[1].Length >= 3 ? p[1].Substring(0, 3) : p[1];
            uint num = BitConverter.ToUInt32(edid, 12);
            if (!string.IsNullOrEmpty(serial)) m.EdidKey = maker + ":" + serial;
            else if (num != 0 && num != 0x01010101) m.EdidKey = p[1] + ":#" + num;
        }
    }

    static string Text(byte[] e, int start)
    {
        var sb = new StringBuilder();
        for (int i = start; i < start + 13 && i < e.Length; i++)
        {
            char c = (char)e[i];
            if (c == '\n' || c == '\0') break;
            if (char.IsLetterOrDigit(c) || c == '-' || c == ' ' || c == '_' || c == '.') sb.Append(c);
        }
        return sb.ToString().Trim();
    }
}
