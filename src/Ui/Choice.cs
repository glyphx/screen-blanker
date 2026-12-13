// A drop-down entry: display text with a value behind it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// A combo-box entry with a value behind its text.
class Choice
{
    public readonly int Value;
    readonly string text;
    public Choice(int value, string text) { Value = value; this.text = text; }
    public override string ToString() { return text; }
}
