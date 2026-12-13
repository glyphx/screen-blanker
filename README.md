# ScreenBlanker

A Windows tray app that blacks out chosen monitors when you're not using them, and can also put
them into real standby. Built for a multi-monitor setup with an OLED main screen.

Each screen has its own settings:

- **When** it blacks out: after a timeout of no input anywhere on the PC, or of that screen not
  being used (the pointer and the active window are elsewhere).
- **How**: an always-on-top black window, faded in over a few seconds (any input cancels).
- **Standby** once black (optional): DDC/CI power off, switching the monitor to an empty input, or
  disconnecting it from the Windows layout. Only methods the monitor supports are offered.
- **Standby tester** ("Test standby methods..." in the settings window): shows what the monitor
  says it supports (lookup), then tries any method for a few seconds and undoes it, asking whether
  the screen went dark and came back (test). Answers are saved per monitor; methods that worked
  can be chosen for the screen, even ones the monitor doesn't list.

The settings window's map draws each screen as it is right now: lit if it's on, black if it's
blacked out.

It wakes on real input: mouse movement beyond a small threshold (so sensor jitter doesn't count),
clicks, keys, touch/pen, and game controllers. Ctrl+Alt+Shift+B always wakes everything and pauses
for an hour.

## Build and run

Needs only Windows (it uses the C# 5 compiler that ships with .NET Framework 4.x).

```powershell
.\build.ps1             # builds ScreenBlanker.exe
.\build.ps1 -Restart    # stop the running copy, build, start it again
.\ScreenBlanker.exe     # starts in the tray; run it again to open the settings window
```

Command-line flags: `--open` (show the settings window), `--exit` (ask the running copy to undo any
standby, wake its screens and quit; waits until it has), `--diag` (write `ScreenBlanker-diag.txt`
and exit), `--log` (log decisions to `ScreenBlanker.log`), `--settings <file>` (use another
settings file).

Settings live in `ScreenBlanker.ini` next to the exe (not in git).

## How it works

Every 250 ms the main loop (`App/BlankerContext.cs`, `Tick`) does this:

1. **Notice input** (`App/BlankerContext.Activity.cs`). Raw Input (`Input/InputWatcher.cs`) reports
   each real mouse/keyboard/touch event; game controllers are polled (`Input/Controllers.cs`).
   Windows' own idle timer catches what Raw Input can't see (admin windows, the lock screen).
   Each piece of input is credited to a screen: mouse to the screen under the pointer, keys and
   controllers to the screen with the active window.
2. **Wake** any black screen whose wake condition is met (`App/BlankerContext.Blanking.cs`).
3. **Black out** any screen that has been idle long enough: show a `BlackForm`, fade it in, then
   (once fully black) hide the pointer if it rests there and start standby.
4. **Standby** (`App/BlankerContext.Standby.cs`) runs DDC/CI commands one at a time on a
   background thread (`QueueDdc`), so "switch away" can never land after "switch back".
   Disconnecting uses `Monitors/DisplayLayout.cs` and is undone by restoring the saved layout.

Safety nets: a watchdog restarts the app if the UI thread freezes (`Util/Watchdog.cs`); anything
left in standby is recorded in the settings file and undone on the next start; the pointer is
restored on exit or crash; a crash while a screen is disconnected re-applies Windows' saved
layout.

## Files

| Folder | What's there |
|---|---|
| `src/Program.cs` | Entry point, command-line options, single-instance and crash handling |
| `src/App/` | `BlankerContext`, the app itself, split by topic into partial-class files |
| `src/Input/` | Raw Input watcher and hotkey, game controllers, the wake-key catcher |
| `src/Blanking/` | The black window, pointer hiding, per-screen blank state |
| `src/Monitors/` | Monitor identity (EDID), DDC/CI commands and capabilities, Windows layout |
| `src/Settings/` | The settings file and per-screen settings |
| `src/Ui/` | Settings window, monitor map, standby tester, shared window base (dark mode, layout) |
| `src/Util/` | Win32 declarations, log, watchdog, `--diag` report |

## Monitor identity

Windows renumbers displays (`\\.\DISPLAY3`) after driver or GPU changes, and port paths change with
the cable or GPU. Monitors are recognized by maker + serial number from their EDID, falling back to
the port path; saved entries follow a monitor to a new port automatically
(`BlankerContext.Monitors.cs`, `ReconcileTargets`).

## Monitor quirks found on this setup

- **ASUS XG32UCWG (OLED):** lists power modes `01 05` only. Mode 4 (standard off) and modes 2-3
  are ignored; mode 5 is a hard power-off that only the power button undoes. It reports "on" even
  while off, so its power reading can't be trusted. Switching its input (VCP 60) to an empty one
  (HDMI 2) works as standby, and it switches back over DisplayPort.
- **ASUS VG248:** standard DDC/CI off (mode 4) works; it takes 3-4 s to answer after waking.
- **NVIDIA G-SYNC monitor:** answers DDC/CI (brightness) but has no power or input control; only
  disconnecting it in Windows puts it in standby.
- **Any monitor on another input** may answer DDC/CI with a generic list for a different model:
  the XG32UCWG on HDMI 1 answered as "FALCON", with power modes and inputs it doesn't have. The app
  compares the model in that list with the monitor's real name (EDID) and ignores a mismatched
  answer (`DdcInfo.Mismatch`).

## Testing

There are no automated tests; changes are checked by running the app:

- `.\build.ps1 -TestBuild` builds `ScreenBlanker-test.exe`, which logs every kind of activity once
  a second. Run it with `--settings <test.ini> --log` so your own settings aren't touched.
- Stop the real copy first with `.\ScreenBlanker.exe --exit` (it undoes its standby before
  quitting; only one copy runs at a time), and start it again afterwards.
- Never kill a copy while a screen is disconnected or switched away: a killed copy can't switch it
  back. Use `--exit`, or check that its settings file's `standbyActive=` line is empty. If a screen
  does stay disconnected, press Win+P and choose Extend; if one stays on another input, select the
  right input with the monitor's buttons.
