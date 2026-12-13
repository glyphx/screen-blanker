// The settings window: monitor map, the selected screen's settings, and general settings.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class SettingsWindow : AppWindow
{
    static readonly int[] Timeouts = { 15, 30, 60, 120, 300, 600, 900, 1800, 3600 };
    static readonly int[] Fades = { 0, 2, 5, 10, 20, 30 };

    readonly BlankerContext ctx;
    readonly MonitorMap map;
    readonly Label screenHeader;
    readonly CheckBox enabledBox, swallowBox, startupBox, logBox, darkBox;
    readonly ComboBox timeoutBox, modeBox, fadeBox, moveBox, standbyBox;
    readonly Label standbyNote, statusLabel, pauseLabel;
    readonly Button pauseButton, blankButton;
    readonly System.Windows.Forms.Timer refresh;
    string selectedKey, layoutSignature;
    bool loading;
    DdcInfo shownInfo; // what the selected monitor supports over DDC/CI, once known

    public SettingsWindow(BlankerContext ctx)
    {
        this.ctx = ctx;
        Text = "ScreenBlanker";
        Icon = ctx.tray.Icon;
        Font = SystemFonts.MessageBoxFont;
        StartPosition = FormStartPosition.CenterScreen;
        int em = Font.Height;
        ClientSize = new Size(em * 44, em * 42);
        MinimumSize = new Size(em * 32, em * 36);

        var root = new TableLayoutPanel();
        root.Dock = DockStyle.Fill;
        root.Padding = new Padding(em / 2);
        root.ColumnCount = 1;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);

        AddRow(root, Note("Click a screen to choose how it blacks out. Lit screens are on; black ones are blacked out right now.", em));

        map = new MonitorMap(ctx);
        map.Dock = DockStyle.Fill;
        map.MinimumSize = new Size(0, em * 8);
        map.Selected += SelectScreen;
        AddRow(root, map, true);

        // The selected screen.
        screenHeader = Heading("", em);
        AddRow(root, screenHeader);
        var grid = Grid();
        enabledBox = Check("Black out this screen");
        AddRow(grid, null, enabledBox);
        timeoutBox = Combo();
        AddRow(grid, "Black out after", timeoutBox);
        modeBox = Combo();
        modeBox.Items.Add(new Choice(0, "no input anywhere on the PC"));
        modeBox.Items.Add(new Choice(1, "this screen isn't being used (pointer and active window elsewhere)"));
        AddRow(grid, "Counting time with", modeBox);
        fadeBox = Combo();
        AddRow(grid, "Fade to black", fadeBox);
        standbyBox = Combo();
        AddRow(grid, "Standby when black", standbyBox);
        standbyNote = Note("", em);
        standbyNote.Margin = new Padding(em, 0, 3, em / 3);
        AddRow(grid, null, standbyNote);
        statusLabel = new Label();
        statusLabel.AutoSize = true;
        statusLabel.Anchor = AnchorStyles.Left;
        AddRow(grid, "Right now", statusLabel);
        var buttons = Flow();
        blankButton = Btn("Black out now", delegate { var m = SelectedMonitor(); if (m != null) ctx.Blank(m, true); });
        buttons.Controls.Add(blankButton);
        buttons.Controls.Add(Btn("Identify screens", delegate { ctx.Identify(); }));
        buttons.Controls.Add(Btn("Test standby methods...", delegate { var m = SelectedMonitor(); if (m != null) OpenTester(m); }));
        AddRow(grid, null, buttons);
        AddRow(root, grid);

        // General settings.
        AddRow(root, Heading("General", em));
        var g2 = Grid();
        var pauseRow = Flow();
        pauseButton = Btn("Pause for 1 hour", delegate { ctx.SetPause(ctx.IsPaused ? DateTime.MinValue : DateTime.Now.AddHours(1)); RefreshLive(); });
        pauseLabel = new Label();
        pauseLabel.AutoSize = true;
        pauseLabel.Anchor = AnchorStyles.Left;
        pauseLabel.Margin = new Padding(em / 2, em / 3, 3, 3);
        pauseRow.Controls.Add(pauseButton);
        pauseRow.Controls.Add(pauseLabel);
        AddRow(g2, null, pauseRow);
        swallowBox = Check("Swallow the key that wakes a black screen (when the active window is on it)");
        AddRow(g2, null, swallowBox);
        moveBox = Combo();
        AddRow(g2, "Mouse movement that counts", moveBox);
        startupBox = Check("Start with Windows");
        AddRow(g2, null, startupBox);
        logBox = Check("Keep a log file (for troubleshooting)");
        AddRow(g2, null, logBox);
        darkBox = Check("Dark mode");
        darkBox.Checked = ctx.settings.DarkMode;
        darkBox.CheckedChanged += delegate
        {
            ctx.settings.DarkMode = darkBox.Checked;
            ctx.settings.Save();
            BeginInvoke((Action)delegate { var c = ctx; Close(); c.OpenSettings(); }); // reopen in the new look
        };
        AddRow(g2, null, darkBox);
        AddRow(g2, null, Note(BlankerContext.HotkeyText + " wakes every screen and pauses for an hour; press it again to resume.", em));
        AddRow(root, g2);

        var bottom = Flow();
        bottom.FlowDirection = FlowDirection.RightToLeft;
        bottom.Dock = DockStyle.Fill;
        var close = Btn("Close", delegate { Close(); });
        bottom.Controls.Add(close);
        CancelButton = close;
        AddRow(root, bottom);

        // Wire up the controls (after creation, so loading values doesn't trigger changes).
        enabledBox.CheckedChanged += delegate
        {
            if (loading) return;
            var m = SelectedMonitor();
            if (m == null) return;
            ctx.SetEnabled(m, enabledBox.Checked);
            UpdateEnabledState();
            map.Invalidate();
        };
        timeoutBox.SelectedIndexChanged += delegate { Change(c => c.TimeoutSec = ((Choice)timeoutBox.SelectedItem).Value); };
        modeBox.SelectedIndexChanged += delegate
        {
            Change(c => c.PerScreen = ((Choice)modeBox.SelectedItem).Value == 1);
            if (!loading && selectedKey != null) ctx.lastUsed[selectedKey] = Native.Now(); // start counting fresh
            UpdateStandbyNote();
        };
        fadeBox.SelectedIndexChanged += delegate { Change(c => c.FadeSec = ((Choice)fadeBox.SelectedItem).Value); };
        standbyBox.SelectedIndexChanged += delegate
        {
            var ch = standbyBox.SelectedItem as Choice;
            if (ch != null) Change(c => { c.Standby = ch.Value >> 8; c.StandbyValue = ch.Value & 0xFF; });
            UpdateStandbyNote();
        };
        swallowBox.CheckedChanged += delegate { if (loading) return; ctx.settings.SwallowWakeKey = swallowBox.Checked; ctx.settings.Save(); };
        moveBox.SelectedIndexChanged += delegate
        {
            if (loading) return;
            int v = ((Choice)moveBox.SelectedItem).Value;
            ctx.settings.MoveThreshold = v;
            ctx.input.MoveThreshold = v;
            ctx.settings.Save();
        };
        startupBox.CheckedChanged += delegate { if (!loading) ctx.SetStartup(startupBox.Checked); };
        logBox.CheckedChanged += delegate { if (loading) return; ctx.settings.Logging = logBox.Checked; ctx.settings.Save(); ctx.ApplyLogSetting(); };

        LoadGeneral();
        layoutSignature = LayoutSignature();
        var first = ctx.monitors.Find(x => x.Screen.Primary && ctx.IsTarget(x)) ?? ctx.monitors.Find(ctx.IsTarget)
                 ?? ctx.monitors.Find(x => x.Screen.Primary) ?? (ctx.monitors.Count > 0 ? ctx.monitors[0] : null);
        SelectScreen(first == null ? null : first.Key);

        refresh = new System.Windows.Forms.Timer();
        refresh.Interval = 500;
        refresh.Tick += delegate { RefreshLive(); };
        refresh.Start();

        dark = ctx.settings.DarkMode;
        map.Dark = dark;
        if (dark) ApplyDark(this);

        // Size the window to fit everything at this screen's scaling, within the screen; the
        // map gets whatever room is left. (Too small, and the rows would overlap the map.)
        var need = root.GetPreferredSize(new Size(ClientSize.Width, 0));
        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        int frame = Height - ClientSize.Height;
        int fit = need.Height + em * 6;
        ClientSize = new Size(ClientSize.Width, Math.Min(Math.Max(ClientSize.Height, fit), work.Height - frame));
        MinimumSize = new Size(MinimumSize.Width, Math.Min(need.Height + frame, work.Height));
        CreateHandle();
        FormClosed += delegate { refresh.Stop(); refresh.Dispose(); };
    }

    MonitorInfo SelectedMonitor() { return ctx.monitors.Find(x => x.Key == selectedKey); }

    void SelectScreen(string key)
    {
        selectedKey = key;
        map.SelectedKey = key;
        map.Invalidate();
        LoadScreen();
    }

    // Fill the screen controls from the selected monitor's settings.
    void LoadScreen()
    {
        var m = SelectedMonitor();
        loading = true;
        screenHeader.Text = m == null ? "No screen selected" : m.Label;
        var c = m == null ? null : ctx.ConfigOf(m);
        var v = c ?? ctx.settings.Defaults;
        enabledBox.Checked = c != null && c.Enabled;
        Fill(timeoutBox, Timeouts, v.TimeoutSec, s => BlankerContext.FormatSecs(s));
        modeBox.SelectedIndex = v.PerScreen ? 1 : 0;
        Fill(fadeBox, Fades, v.FadeSec, s => s == 0 ? "no fade" : "over " + BlankerContext.FormatSecs(s));
        loading = false;
        shownInfo = null;
        if (m != null) lock (ctx.ddcInfos) ctx.ddcInfos.TryGetValue(m.Key, out shownInfo);
        FillStandby();
        if (m != null && shownInfo == null) CheckDdc(m);
        UpdateEnabledState();
        RefreshLive();
    }

    void LoadGeneral()
    {
        loading = true;
        swallowBox.Checked = ctx.settings.SwallowWakeKey;
        Fill(moveBox, new[] { 1, 30, 150 }, ctx.settings.MoveThreshold,
             s => s == 1 ? "any twitch" : s == 30 ? "a small move (default)" : s == 150 ? "a deliberate move" : s + " counts");
        startupBox.Checked = ctx.IsStartupEnabled();
        logBox.Checked = ctx.settings.Logging;
        loading = false;
    }

    void Change(Action<ScreenConfig> apply)
    {
        if (loading) return;
        var m = SelectedMonitor();
        if (m == null) return;
        apply(ctx.EnsureConfig(m));
        ctx.settings.Save();
        map.Invalidate();
    }

    void UpdateEnabledState()
    {
        bool on = enabledBox.Checked;
        timeoutBox.Enabled = modeBox.Enabled = fadeBox.Enabled = on;
        standbyBox.Enabled = on;
        blankButton.Enabled = SelectedMonitor() != null;
    }

    // Ask the monitor (on the DDC thread) what it supports, then refresh the standby choices.
    void CheckDdc(MonitorInfo m)
    {
        string key = m.Key;
        string dev = m.DeviceName;
        ctx.QueueDdc(delegate
        {
            var info = ctx.DdcInfoFor(m);
            ctx.OnUi(delegate
            {
                if (IsDisposed || key != selectedKey) return; // closed, or another screen selected
                shownInfo = info;
                FillStandby();
            });
        });
    }

    // The standby choices this monitor supports, with the saved one selected.
    void FillStandby()
    {
        var m = SelectedMonitor();
        var c = m == null ? null : ctx.ConfigOf(m);
        var v = c ?? ctx.settings.Defaults;
        int savedValue = v.Standby == BlankerContext.StandbyPower && v.StandbyValue == 0 ? 4 : v.StandbyValue; // 0 meant mode 4
        int saved = v.Standby == BlankerContext.StandbyNone ? 0
                  : (v.Standby << 8) | (v.Standby == BlankerContext.StandbyDisconnect ? 0 : savedValue);
        loading = true;
        standbyBox.Items.Clear();
        standbyBox.Items.Add(new Choice(0, "no, just the black window"));
        foreach (var option in StandbyOptions(m)) standbyBox.Items.Add(option);
        Choice pick = null;
        foreach (Choice ch in standbyBox.Items) if (ch.Value == saved) pick = ch;
        if (pick == null)
        {
            pick = new Choice(saved, "yes: " + BlankerContext.StandbyName(v.Standby, savedValue) + (shownInfo != null ? " (not offered or tested for this monitor)" : ""));
            standbyBox.Items.Add(pick);
        }
        standbyBox.SelectedItem = pick;
        loading = false;
        UpdateStandbyNote();
    }

    // The standby methods worth offering for a monitor: what it lists (unless tested not to work),
    // plus anything the standby tester confirmed works, which is marked as tested.
    List<Choice> StandbyOptions(MonitorInfo m)
    {
        var list = new List<Choice>();
        if (m == null) return list;
        Action<int, int, bool> offer = (method, value, listed) =>
        {
            string result = ctx.TestResultOf(m, method, value);
            string name = "yes: " + BlankerContext.StandbyName(method, value);
            if (result == BlankerContext.Works) list.Add(new Choice((method << 8) | value, name + "  (tested: works)"));
            else if (result == null && listed) list.Add(new Choice((method << 8) | value, name));
        };
        foreach (int mode in new[] { 4, 2, 3, 5 })
            offer(BlankerContext.StandbyPower, mode, mode == 4 && shownInfo != null && shownInfo.CanSwitchOff);
        if (shownInfo != null)
            foreach (int input in shownInfo.OtherInputs) offer(BlankerContext.StandbyInput, input, true);
        offer(BlankerContext.StandbyDisconnect, 0, ctx.monitors.Count > 1);
        return list;
    }

    void OpenTester(MonitorInfo m)
    {
        var tester = new StandbyTestWindow(ctx, m);
        tester.Owner = this;
        tester.FormClosed += delegate { if (!IsDisposed) LoadScreen(); }; // show new results and choices
        tester.Show();
    }

    void UpdateStandbyNote()
    {
        var ch = standbyBox.SelectedItem as Choice;
        int method = ch == null ? 0 : ch.Value >> 8, target = ch == null ? 0 : ch.Value & 0xFF;
        bool perScreen = modeBox.SelectedIndex == 1;
        string text;
        if (method == BlankerContext.StandbyPower)
            text = "Sends DDC/CI power mode " + (target == 0 ? 4 : target) + " once the screen is black, and 'on' when you use the screen again.";
        else if (method == BlankerContext.StandbyInput)
            text = "Make sure nothing is plugged into " + Ddc.InputName(target) + ". The monitor shows that empty input (and goes into its own standby) until you use the screen, then switches back"
                 + (shownInfo != null && shownInfo.CurrentInput >= 0 ? " to " + Ddc.InputName(shownInfo.CurrentInput) : "") + ".";
        else if (method == BlankerContext.StandbyDisconnect)
            text = "Windows treats the monitor as unplugged while it sleeps: its windows move to other screens, and come back when it reconnects on input anywhere."
                 + (perScreen ? " This needs 'no input anywhere on the PC' above; with per-screen timing it won't disconnect." : "");
        else
            text = "The monitor stays on, showing black.";
        if (shownInfo == null && SelectedMonitor() != null) text += " Checking what else this monitor supports...";
        standbyNote.Text = text;
    }

    // Twice a second: live status, pause state, and a monitor plugged in or out.
    void RefreshLive()
    {
        string sig = LayoutSignature();
        if (sig != layoutSignature)
        {
            layoutSignature = sig;
            if (SelectedMonitor() == null) SelectScreen(ctx.monitors.Count > 0 ? ctx.monitors[0].Key : null);
            else LoadScreen();
        }
        var m = SelectedMonitor();
        statusLabel.Text = m == null ? "" : ctx.StatusOf(m);
        pauseButton.Text = ctx.IsPaused ? "Resume" : "Pause for 1 hour";
        pauseLabel.Text = ctx.IsPaused ? "Blackouts are " + ctx.PauseText() + "." : "Blackouts are running.";
        map.Invalidate();
    }

    string LayoutSignature()
    {
        var sb = new StringBuilder();
        foreach (var m in ctx.monitors) sb.Append(m.Key).Append(m.Screen.Bounds).Append(';');
        return sb.ToString();
    }

}
