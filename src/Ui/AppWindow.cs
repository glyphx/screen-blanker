// Shared base for the app's windows: dark mode and small layout helpers.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class AppWindow : Form
{
    // Set before the window handle is created; picks the dark title bar and colors.
    protected bool dark;

    // ----- small layout helpers -----
    protected static void Fill(ComboBox box, int[] values, int current, Func<int, string> text)
    {
        box.Items.Clear();
        bool found = false;
        foreach (int v in values) { box.Items.Add(new Choice(v, text(v))); if (v == current) found = true; }
        if (!found) box.Items.Add(new Choice(current, text(current) + " (custom)"));
        foreach (Choice c in box.Items) if (c.Value == current) { box.SelectedItem = c; break; }
    }

    protected static void AddRow(TableLayoutPanel g, Control c, bool fill = false)
    {
        int row = g.RowCount;
        g.RowCount = row + 1;
        g.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
        g.Controls.Add(c, 0, row);
        if (g.ColumnCount > 1) g.SetColumnSpan(c, g.ColumnCount);
    }

    protected static void AddRow(TableLayoutPanel g, string label, Control c)
    {
        if (label == null) { AddRow(g, c); return; }
        int row = g.RowCount;
        g.RowCount = row + 1;
        g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var l = new Label();
        l.Text = label;
        l.AutoSize = true;
        l.Anchor = AnchorStyles.Left;
        g.Controls.Add(l, 0, row);
        g.Controls.Add(c, 1, row);
    }

    protected static TableLayoutPanel Grid()
    {
        var g = new TableLayoutPanel();
        g.Dock = DockStyle.Top;
        g.AutoSize = true;
        g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        g.ColumnCount = 2;
        g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return g;
    }

    protected Label Heading(string text, int em)
    {
        var l = new Label();
        l.Text = text;
        l.AutoSize = true;
        l.Font = new Font(Font.FontFamily, Font.Size * 1.2f, FontStyle.Bold);
        l.Margin = new Padding(0, em / 2, 0, em / 4);
        return l;
    }

    protected static FlowLayoutPanel Flow()
    {
        var f = new FlowLayoutPanel();
        f.AutoSize = true;
        f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        f.WrapContents = false;
        f.Margin = new Padding(0);
        return f;
    }

    protected static CheckBox Check(string text)
    {
        var c = new CheckBox();
        c.Text = text;
        c.AutoSize = true;
        return c;
    }

    // ----- dark mode -----
    static readonly Color DarkBack = Color.FromArgb(32, 32, 32), DarkPanel = Color.FromArgb(24, 24, 24),
        DarkText = Color.FromArgb(232, 232, 232), DarkMuted = Color.FromArgb(160, 160, 160),
        DarkInput = Color.FromArgb(45, 45, 45), DarkBorder = Color.FromArgb(85, 85, 85);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!dark) return;
        int on = 1; // dark title bar (attribute 20; 19 on older Windows 10 builds)
        if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4);
    }

    protected static void ApplyDark(Control c)
    {
        if (c is Form) { c.BackColor = DarkBack; c.ForeColor = DarkText; }
        else if (c is MonitorMap) c.BackColor = DarkPanel;
        else if (c is ListBox)
        {
            c.BackColor = DarkInput;
            c.ForeColor = DarkText;
            ((ListBox)c).BorderStyle = BorderStyle.FixedSingle;
        }
        else if (c is ComboBox)
        {
            // Windows' own dark drop-down style (arrow and list included).
            var cb = (ComboBox)c;
            cb.BackColor = DarkInput;
            cb.ForeColor = DarkText;
            if (cb.IsHandleCreated) SetWindowTheme(cb.Handle, "DarkMode_CFD", null);
            else cb.HandleCreated += delegate { SetWindowTheme(cb.Handle, "DarkMode_CFD", null); };
        }
        else if (c is Button)
        {
            var b = (Button)c;
            b.FlatStyle = FlatStyle.Flat;
            b.UseVisualStyleBackColor = false;
            b.BackColor = DarkInput;
            b.ForeColor = DarkText;
            b.FlatAppearance.BorderColor = DarkBorder;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(60, 60, 60);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(75, 75, 75);
        }
        else if (c is Label && c.ForeColor == SystemColors.GrayText) c.ForeColor = DarkMuted;
        foreach (Control child in c.Controls) ApplyDark(child);
    }

    protected static ComboBox Combo()
    {
        var c = new ComboBox();
        c.DropDownStyle = ComboBoxStyle.DropDownList;
        c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        return c;
    }

    protected static Button Btn(string text, EventHandler click)
    {
        var b = new Button();
        b.Text = text;
        b.AutoSize = true;
        b.Click += click;
        return b;
    }

    protected static Label Note(string text, int em)
    {
        var l = new Label();
        l.Text = text;
        l.AutoSize = true;
        l.MaximumSize = new Size(em * 40, 0); // wrap long text
        l.ForeColor = SystemColors.GrayText;
        return l;
    }
}
