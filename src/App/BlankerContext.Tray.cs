// BlankerContext: pause, the global hotkey, the tray menu, and Identify.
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
    // ---------- pause and hotkey ----------
    internal bool IsPaused { get { return DateTime.Now < settings.PausedUntil; } }

    internal void SetPause(DateTime until)
    {
        settings.PausedUntil = until;
        if (IsPaused) UnblankAll("paused");
        settings.Save();
        UpdateTooltip();
        Log.Write(IsPaused ? "Paused (" + PauseText() + ")" : "Resumed");
    }

    internal string PauseText()
    {
        if (settings.PausedUntil == DateTime.MaxValue) return "paused until resumed";
        return "paused until " + settings.PausedUntil.ToShortTimeString();
    }

    // Ctrl+Alt+Shift+B: a way out that doesn't depend on input detection.
    // Wakes every screen and pauses for an hour; pressed again while paused, resumes.
    void OnHotkey()
    {
        Log.Write("Hotkey pressed");
        if (blanks.Count > 0 || !IsPaused)
        {
            UnblankAll("hotkey");
            SetPause(DateTime.Now.AddHours(1));
            tray.ShowBalloonTip(3000, "ScreenBlanker", "Paused for 1 hour. Press " + HotkeyText + " again to resume.", ToolTipIcon.None);
        }
        else
        {
            SetPause(DateTime.MinValue);
            tray.ShowBalloonTip(3000, "ScreenBlanker", "Resumed.", ToolTipIcon.None);
        }
    }

    // ---------- tray menu ----------
    void BuildMenu()
    {
        RefreshMonitors();
        var menu = tray.ContextMenuStrip;
        menu.Items.Clear();

        var open = new ToolStripMenuItem("Open settings...");
        open.Font = new Font(open.Font, FontStyle.Bold);
        open.Click += delegate { OpenSettings(); };
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());

        var header = new ToolStripMenuItem("Screens to black out:");
        header.Enabled = false;
        menu.Items.Add(header);
        foreach (var mon in monitors)
        {
            var m = mon;
            var item = new ToolStripMenuItem("   " + m.Label);
            item.Checked = IsTarget(m);
            item.Click += delegate { ToggleTarget(m); };
            menu.Items.Add(item);
        }
        var identify = new ToolStripMenuItem("Identify screens");
        identify.Click += delegate { Identify(); };
        menu.Items.Add(identify);
        menu.Items.Add(new ToolStripSeparator());

        var now = new ToolStripMenuItem("Black out now (or double-click icon)");
        now.Enabled = monitors.Exists(IsTarget);
        now.Click += delegate { BlankNow(); };
        menu.Items.Add(now);

        if (IsPaused)
        {
            var resume = new ToolStripMenuItem("Resume  (" + PauseText() + ")");
            resume.Font = new Font(resume.Font, FontStyle.Bold);
            resume.Click += delegate { SetPause(DateTime.MinValue); };
            if (hotkeyOk) resume.ShortcutKeyDisplayString = HotkeyText;
            menu.Items.Add(resume);
        }
        else
        {
            var pause = new ToolStripMenuItem("Pause for 1 hour");
            pause.Click += delegate { SetPause(DateTime.Now.AddHours(1)); };
            if (hotkeyOk) pause.ShortcutKeyDisplayString = HotkeyText;
            menu.Items.Add(pause);
        }
        var pauseFor = new ToolStripMenuItem(IsPaused ? "Change pause" : "Pause for...");
        foreach (int p in PauseChoices)
        {
            int mins = p;
            var pi = new ToolStripMenuItem(FormatSecs(mins * 60));
            pi.Click += delegate { SetPause(DateTime.Now.AddMinutes(mins)); };
            pauseFor.DropDownItems.Add(pi);
        }
        pauseFor.DropDownItems.Add(new ToolStripSeparator());
        var forever = new ToolStripMenuItem("Until I resume");
        forever.Click += delegate { SetPause(DateTime.MaxValue); };
        pauseFor.DropDownItems.Add(forever);
        menu.Items.Add(pauseFor);

        if (!hotkeyOk)
        {
            var hk = new ToolStripMenuItem(HotkeyText + " is taken by another app");
            hk.Enabled = false;
            menu.Items.Add(hk);
        }
        menu.Items.Add(new ToolStripSeparator());
        var exit = new ToolStripMenuItem("Exit");
        exit.Click += delegate { ExitApp("exit"); };
        menu.Items.Add(exit);
    }

    // Leave cleanly: let queued DDC/CI work finish, then undo any test or standby right away
    // (the process is ending), wake every screen and quit. Used by the tray menu and --exit.
    internal void ExitApp(string why)
    {
        if (exiting) return;
        Log.Write("Exiting (" + why + ")");
        exiting = true;                 // from now on DDC/CI work runs immediately, in order
        ddcWork.CompleteAdding();
        if (ddcThread != null) ddcThread.Join(20000);
        if (test != null) UndoTest(test, delegate { }, delegate { });
        UnblankAll(why);
        keyCatcher.Remove();
        timer.Stop();
        if (window != null && !window.IsDisposed) window.Close();
        tray.Visible = false;
        Application.Exit();
    }

    internal void Identify()
    {
        var forms = new List<Form>();
        foreach (var m in monitors)
        {
            var b = m.Screen.Bounds;
            var r = new Rectangle(b.X + b.Width / 2 - 150, b.Y + b.Height / 2 - 150, 300, 300);
            var f = new BlackForm(r, 1.0);
            f.Cursor = Cursors.Default;
            f.BackColor = IsTarget(m) ? Color.DarkRed : Color.FromArgb(40, 40, 40);
            var lbl = new Label();
            lbl.Text = m.Number.ToString();
            lbl.ForeColor = Color.White;
            lbl.Font = new Font("Segoe UI", 120, FontStyle.Bold);
            lbl.TextAlign = ContentAlignment.MiddleCenter;
            lbl.Dock = DockStyle.Fill;
            f.Controls.Add(lbl);
            f.Show();
            f.Bounds = r;
            forms.Add(f);
        }
        var t = new System.Windows.Forms.Timer();
        t.Interval = 2500;
        t.Tick += delegate { t.Stop(); t.Dispose(); foreach (var f in forms) { f.Close(); f.Dispose(); } };
        t.Start();
    }
}
