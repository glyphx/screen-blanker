# Notes for AI agents working on ScreenBlanker

Read README.md first: it explains what the app does, the main loop, and the file layout.

## Building

- `.\build.ps1` (PowerShell). `-Restart` stops the running copy, builds, and starts it again.
- The compiler is the .NET Framework 4.x `csc.exe` that ships with Windows: **C# 5 only**. No
  string interpolation (`$"..."`), `?.`, `nameof`, `=>` members, `out var`, tuples, or auto-property
  initializers. A build error like `Invalid token '=>'` means C# 6+ syntax slipped in.
- The exe is locked while it runs: stop it before building (or use `-Restart`).

## Code conventions

- One class per file, grouped by folder. `BlankerContext` is a partial class split by topic
  (`App/BlankerContext.*.cs`); add new behavior to the file whose topic it fits, or a new one.
- Members other classes need are `internal`; everything else stays private.
- Comments say why, in plain words, for a reader who doesn't know Win32. Keep them current.
- Runs on the UI thread except: DDC/CI work (always through `QueueDdc`, never directly from the
  UI thread, because each call can take a second) and the watchdog thread.

## Testing safely on the user's PC

- Use a separate settings file (`--settings <scratch>\test.ini --log`) and a test build
  (`.\build.ps1 -TestBuild`). Don't edit the user's `ScreenBlanker.ini` for tests.
- Only one copy runs at a time. Stop the user's copy with `.\ScreenBlanker.exe --exit` (it undoes
  any standby and wakes screens before quitting) and start it again right after the test.
- **Never `Stop-Process` a copy** while its settings file has a non-empty `standbyActive=` line: a
  killed copy leaves that monitor disconnected or on another input. (This happened: a killed copy
  left the XG32UCWG on HDMI 1 and the user had to switch it by hand.) If you must kill a test copy,
  first wake it (send `WM_HOTKEY` id 1 to its message-only window), then check `standbyActive=`.
- Software can't see whether a monitor actually turned off or came back (some monitors report
  "on" while off). Ask the user what the screen did; don't infer it from readings.
- Never send power mode 5 (VCP D6=5) to the XG32UCWG: only its power button brings it back.
- A monitor that isn't on the PC's input answers DDC/CI as a different model (the XG32UCWG on
  HDMI 1 says "FALCON"). Don't trust capabilities or input readings without checking the model
  name; `DdcInfo.Mismatch` does this.
- The user's own settings put the XG32UCWG on HDMI 1 as its standby, so it is often "away" when
  idle. That's normal; it switches back when the screen is used.
