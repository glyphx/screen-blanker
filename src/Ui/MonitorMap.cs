// The clickable map of monitors at the top of the settings window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

class MonitorMap : Control
{
    readonly BlankerContext ctx;
    readonly List<KeyValuePair<string, Rectangle>> hits = new List<KeyValuePair<string, Rectangle>>();
    public string SelectedKey;
    public event Action<string> Selected;

    public bool Dark;

    public MonitorMap(BlankerContext ctx)
    {
        this.ctx = ctx;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = SystemColors.Window;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        hits.Clear();
        var mons = ctx.monitors;
        if (mons.Count == 0) return;
        Rectangle all = mons[0].Screen.Bounds;
        foreach (var m in mons) all = Rectangle.Union(all, m.Screen.Bounds);
        float pad = Font.Height;
        float scale = Math.Min((Width - 2 * pad) / all.Width, (Height - 2 * pad) / all.Height);
        if (scale <= 0) return;
        float ox = (Width - all.Width * scale) / 2 - all.X * scale;
        float oy = (Height - all.Height * scale) / 2 - all.Y * scale;
        int gap = Math.Max(2, Font.Height / 6);

        foreach (var m in mons)
        {
            var sb = m.Screen.Bounds;
            var r = Rectangle.FromLTRB((int)(sb.Left * scale + ox) + gap, (int)(sb.Top * scale + oy) + gap,
                                       (int)(sb.Right * scale + ox) - gap, (int)(sb.Bottom * scale + oy) - gap);
            if (r.Width < 4 || r.Height < 4) continue;
            hits.Add(new KeyValuePair<string, Rectangle>(m.Key, r));

            // Drawn by what the screen shows right now: black if it's blacked out, lit if it's on.
            // A screen that's fading darkens along with its fade. (Whether and when it will black
            // out is in the status text.)
            BlankScreen blank;
            double darkness = !ctx.blanks.TryGetValue(m.Key, out blank) ? 0 : blank.Black ? 1 : blank.Form.Opacity;
            Color lit = Dark ? Color.FromArgb(46, 84, 130) : Color.FromArgb(176, 208, 242);
            Color fill = Blend(lit, Color.Black, darkness);
            Color ink = darkness >= 0.5 ? Color.FromArgb(150, 150, 150) : Dark ? Color.FromArgb(240, 240, 240) : Color.FromArgb(20, 32, 48);
            using (var br = new SolidBrush(fill)) g.FillRectangle(br, r);
            bool sel = m.Key == SelectedKey;
            using (var pen = new Pen(sel ? (Dark ? Color.FromArgb(76, 160, 255) : SystemColors.Highlight)
                                         : (Dark ? Color.FromArgb(120, 120, 124) : Color.FromArgb(160, 160, 160)), sel ? gap + 1 : 1))
                g.DrawRectangle(pen, r);

            // Big number in the middle, details underneath, shrunk together to fit the box.
            string details = (string.IsNullOrEmpty(m.Name) ? "" : m.Name + "\n")
                + sb.Width + " × " + sb.Height + (m.Screen.Primary ? "  ·  main" : "") + "\n" + ctx.StatusOf(m);
            int lines = details.Split('\n').Length;
            float textPx = Font.Height * 0.72f;
            float numPx = Math.Min(r.Height * 0.32f, r.Width * 0.3f);
            float need = numPx * 1.2f + lines * textPx * 1.35f, room = r.Height - 6;
            if (need > room) { float f = room / need; numPx *= f; textPx *= f; need = room; }
            textPx = Math.Max(6, textPx);
            numPx = Math.Max(8, numPx);
            float top = r.Top + (r.Height - need) / 2;
            using (var numFont = new Font(Font.FontFamily, numPx, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var textFont = new Font(Font.FontFamily, textPx, GraphicsUnit.Pixel))
            using (var br = new SolidBrush(ink))
            using (var fmt = new StringFormat())
            {
                fmt.Alignment = StringAlignment.Center;
                fmt.LineAlignment = StringAlignment.Near;
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(m.Number.ToString(), numFont, br, new RectangleF(r.Left, top, r.Width, numPx * 1.3f), fmt);
                g.DrawString(details, textFont, br, new RectangleF(r.Left + 2, top + numPx * 1.2f, r.Width - 4, lines * textPx * 1.4f), fmt);
            }
        }
    }

    static Color Blend(Color from, Color to, double t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return Color.FromArgb((int)(from.R + (to.R - from.R) * t), (int)(from.G + (to.G - from.G) * t), (int)(from.B + (to.B - from.B) * t));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        foreach (var h in hits)
            if (h.Value.Contains(e.Location))
            {
                SelectedKey = h.Key;
                Invalidate();
                if (Selected != null) Selected(h.Key);
                return;
            }
    }
}

// The settings window: the monitor map, the selected screen's blackout settings, and
// general settings. Changes apply right away.
