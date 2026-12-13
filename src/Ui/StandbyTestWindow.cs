// The standby tester window: shows what a monitor says it supports (lookup), lets you try each
// standby method on it (test), asks whether the screen went dark and came back, and saves the
// answer. Methods that work can then be used for that screen.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class StandbyTestWindow : AppWindow
{
    static readonly int[] Durations = { 5, 10, 30, 60, 180 };

    // One method that can be tried.
    class Candidate
    {
        public int Method, Value;
        public bool Listed;     // the monitor's capabilities list includes it
        public string Warning;  // asked before running it, if set
        public string Text;
        public override string ToString() { return Text; }
    }

    readonly BlankerContext ctx;
    readonly MonitorInfo mon;
    readonly Label lookupNote, statusLabel, questionLabel;
    readonly ListBox methodList;
    readonly ComboBox durationBox;
    readonly Button runButton, useButton, yesButton, noButton, unsureButton;
    readonly FlowLayoutPanel answerRow;
    readonly int em;
    DdcInfo info;       // what the monitor says over DDC/CI, once known
    Candidate tested;   // the method just tested, while asking about it
    int askStep;        // 1 = "did it go dark?", 2 = "did it come back?"

    public StandbyTestWindow(BlankerContext ctx, MonitorInfo mon)
    {
        this.ctx = ctx;
        this.mon = mon;
        Text = "Test standby methods: " + mon.Label;
        Icon = ctx.tray.Icon;
        Font = SystemFonts.MessageBoxFont;
        StartPosition = FormStartPosition.Manual;
        em = Font.Height;
        ClientSize = new Size(em * 40, em * 34);
        MinimumSize = new Size(em * 30, em * 28);

        var root = new TableLayoutPanel();
        root.Dock = DockStyle.Fill;
        root.Padding = new Padding(em / 2);
        root.ColumnCount = 1;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);

        AddRow(root, Heading("What the monitor says it supports", em));
        lookupNote = Note("Asking the monitor...", em);
        AddRow(root, lookupNote);

        AddRow(root, Heading("Try a method", em));
        AddRow(root, Note("Pick a method and run it. The screen is put in standby for the time you choose, then brought back, and you'll be asked what you saw. This window moves to another screen while testing.", em));
        methodList = new ListBox();
        methodList.Dock = DockStyle.Fill;
        methodList.IntegralHeight = false;
        methodList.SelectedIndexChanged += delegate { UpdateButtons(); };
        AddRow(root, methodList, true);

        var runRow = Flow();
        var durationLabel = new Label();
        durationLabel.Text = "Keep it in standby for";
        durationLabel.AutoSize = true;
        durationLabel.Margin = new Padding(3, em / 3, 3, 3);
        durationBox = Combo();
        durationBox.Width = em * 7;
        Fill(durationBox, Durations, 10, s => BlankerContext.FormatSecs(s));
        runButton = Btn("Run test", delegate { RunSelected(); });
        useButton = Btn("Use this method for the screen", delegate { UseSelected(); });
        runRow.Controls.Add(durationLabel);
        runRow.Controls.Add(durationBox);
        runRow.Controls.Add(runButton);
        runRow.Controls.Add(useButton);
        AddRow(root, runRow);

        statusLabel = Note("", em);
        AddRow(root, statusLabel);
        questionLabel = new Label();
        questionLabel.AutoSize = true;
        questionLabel.MaximumSize = new Size(em * 38, 0);
        questionLabel.Font = new Font(Font, FontStyle.Bold);
        AddRow(root, questionLabel);
        answerRow = Flow();
        yesButton = Btn("Yes", delegate { Answer(true); });
        noButton = Btn("No", delegate { Answer(false); });
        unsureButton = Btn("Not sure", delegate { NotSure(); });
        answerRow.Controls.Add(yesButton);
        answerRow.Controls.Add(noButton);
        answerRow.Controls.Add(unsureButton);
        answerRow.Visible = false;
        AddRow(root, answerRow);

        var bottom = Flow();
        bottom.FlowDirection = FlowDirection.RightToLeft;
        bottom.Dock = DockStyle.Fill;
        var close = Btn("Close", delegate { Close(); });
        bottom.Controls.Add(close);
        AddRow(root, bottom);

        dark = ctx.settings.DarkMode;
        if (dark) ApplyDark(this);
        PlaceAwayFromTestedScreen();
        RefreshList();
        AskMonitor();
    }

    // Stand on a different screen than the one being tested, so you can still see this window.
    void PlaceAwayFromTestedScreen()
    {
        Screen away = null;
        foreach (var s in Screen.AllScreens)
            if (s.DeviceName != mon.DeviceName && (away == null || s.Primary)) away = s;
        var area = (away ?? mon.Screen).WorkingArea;
        Location = new Point(area.X + Math.Max(0, (area.Width - Width) / 2), area.Y + Math.Max(0, (area.Height - Height) / 2));
    }

    // Lookup: what the monitor lists over DDC/CI (on the DDC thread; it takes a second or two).
    void AskMonitor()
    {
        string key = mon.Key, dev = mon.DeviceName;
        ctx.QueueDdc(delegate
        {
            var result = ctx.DdcInfoFor(mon);
            ctx.OnUi(delegate
            {
                if (IsDisposed) return; // window closed meanwhile
                info = result;
                lookupNote.Text = "It " + info.Describe() + ".";
                RefreshList();
            });
        });
    }

    // Every method worth trying on this monitor, with what it lists and any saved test result.
    List<Candidate> Candidates()
    {
        var list = new List<Candidate>();
        if (info != null && info.Answers && !info.Mismatch)
        {
            foreach (int mode in new[] { 4, 2, 3, 5 })
            {
                var c = new Candidate();
                c.Method = BlankerContext.StandbyPower;
                c.Value = mode;
                c.Listed = info.HasCaps ? info.PowerModes.Contains(mode) : mode == 4;
                if (mode == 5) c.Warning = "Power mode 5 is often a hard power-off: the monitor may not come back until you press its power button. Run it?";
                else if (!c.Listed) c.Warning = "The monitor doesn't list power mode " + mode + ", so it will probably ignore it. Run it anyway?";
                list.Add(c);
            }
            foreach (int input in info.Inputs)
            {
                if (input == info.CurrentInput) continue;
                var c = new Candidate();
                c.Method = BlankerContext.StandbyInput;
                c.Value = input;
                c.Listed = true;
                c.Warning = "Make sure nothing you're using is plugged into " + Ddc.InputName(input) + ": the monitor will show that input during the test. Run it?";
                list.Add(c);
            }
        }
        if (ctx.monitors.Count > 1)
        {
            var c = new Candidate();
            c.Method = BlankerContext.StandbyDisconnect;
            c.Listed = true;
            c.Warning = "Windows will treat the monitor as unplugged during the test: its windows move to other screens and come back afterwards. Run it?";
            list.Add(c);
        }
        foreach (var c in list)
        {
            string result = ctx.TestResultOf(mon, c.Method, c.Value);
            string tested = result == BlankerContext.Works ? "tested: works"
                          : result == BlankerContext.StayedOn ? "tested: nothing happened"
                          : result == BlankerContext.NoWake ? "tested: needed a button to come back"
                          : "not tested";
            c.Text = BlankerContext.StandbyName(c.Method, c.Value)
                   + (c.Method == BlankerContext.StandbyPower ? (c.Listed ? "  ·  listed" : "  ·  not listed") : "")
                   + "  ·  " + tested;
        }
        return list;
    }

    void RefreshList()
    {
        var selected = methodList.SelectedItem as Candidate;
        methodList.Items.Clear();
        foreach (var c in Candidates())
        {
            methodList.Items.Add(c);
            if (selected != null && c.Method == selected.Method && c.Value == selected.Value) methodList.SelectedItem = c;
        }
        UpdateButtons();
    }

    void UpdateButtons()
    {
        var c = methodList.SelectedItem as Candidate;
        bool busy = ctx.Testing || askStep != 0;
        runButton.Enabled = c != null && !busy;
        useButton.Enabled = c != null && !busy && ctx.TestedWorks(mon, c.Method, c.Value);
    }

    void RunSelected()
    {
        var c = methodList.SelectedItem as Candidate;
        if (c == null || ctx.Testing) return;
        if (c.Warning != null && MessageBox.Show(this, c.Warning, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        int seconds = ((Choice)durationBox.SelectedItem).Value;
        tested = c;
        PlaceAwayFromTestedScreen();
        // A short countdown, so there's time to look at the screen being tested.
        int count = 3;
        var tick = new System.Windows.Forms.Timer();
        tick.Interval = 1000;
        statusLabel.Text = "Watch " + mon.Label + ". Starting in " + count + "...";
        tick.Tick += delegate
        {
            if (--count > 0) { statusLabel.Text = "Watch " + mon.Label + ". Starting in " + count + "..."; return; }
            tick.Stop();
            tick.Dispose();
            ctx.RunStandbyTest(mon, c.Method, c.Value, seconds,
                text => { if (!IsDisposed) statusLabel.Text = text; },
                delegate { if (!IsDisposed) Ask(1); });
            UpdateButtons();
        };
        tick.Start();
        UpdateButtons();
    }

    void Ask(int step)
    {
        askStep = step;
        questionLabel.Text = step == 1
            ? "Did " + mon.Label + " go dark (or show 'no signal') during the test?"
            : "Did it come back on by itself afterwards (without pressing any button on the monitor)?";
        answerRow.Visible = true;
        UpdateButtons();
    }

    void Answer(bool yes)
    {
        if (askStep == 1 && yes) { Ask(2); return; }
        string result = askStep == 1 ? BlankerContext.StayedOn : yes ? BlankerContext.Works : BlankerContext.NoWake;
        ctx.SaveTestResult(mon, tested.Method, tested.Value, result);
        statusLabel.Text = result == BlankerContext.Works ? "Saved: it works. Select it and click 'Use this method for the screen' to use it."
                         : result == BlankerContext.StayedOn ? "Saved: nothing happened, so this method doesn't work on this monitor."
                         : "Saved: it needed a button. If the screen is still dark, press the monitor's power or input button.";
        EndQuestions();
    }

    void NotSure()
    {
        statusLabel.Text = "Not saved. Try it again, maybe with a longer time.";
        EndQuestions();
    }

    void EndQuestions()
    {
        askStep = 0;
        questionLabel.Text = "";
        answerRow.Visible = false;
        RefreshList();
    }

    void UseSelected()
    {
        var c = methodList.SelectedItem as Candidate;
        if (c == null) return;
        var cfg = ctx.EnsureConfig(mon);
        cfg.Standby = c.Method;
        cfg.StandbyValue = c.Value;
        ctx.settings.Save();
        statusLabel.Text = mon.Label + " will now use: " + BlankerContext.StandbyName(c.Method, c.Value) + "."
                         + (cfg.Enabled ? "" : " (Turn on 'Black out this screen' for it to take effect.)");
    }
}
