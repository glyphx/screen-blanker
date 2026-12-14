# Porting ScreenBlanker to Linux (Ubuntu 26.04)

A brief for the AI agent that writes the Linux version. The Windows version in `src/` was built and
tested in an earlier chat on the Windows side of this same PC. This file carries over what that chat
learned. Read `README.md` and `CLAUDE.md` too: the README explains the behavior to copy, and
CLAUDE.md's safety rules apply here as well.

**Same PC, same monitors, dual boot.** The monitors' quirks below come from their firmware, so they
hold on Linux. The Windows code shows *what* to do. Almost none of *how* it does it carries over.

## What the app does (the feature list to match)

Per screen, each with its own settings:

- **Blackout after a timeout.** Two kinds of idle:
  - **PC idle:** no input anywhere.
  - **Per-screen idle:** that screen isn't being used. The pointer isn't on it and the focused
    window isn't on it.
- **Fade to black.** An overlay fades in over `fadeSec` seconds (default 10). Any input during the
  fade cancels it.
- **Hide the pointer** when it rests on a fully black screen.
- **Black means black.** Nothing shows through, not the top bar or dock or anything else.
- **Wake on real input:**
  - Mouse movement beyond a threshold (default 30 px), so sensor jitter doesn't count.
  - Clicks, keys, touch/pen, and game controllers.
  - Wake follows the same rule as blackout: PC-idle screens wake on any input; per-screen screens
    wake when that screen is used.
- **Swallow the wake key** (on by default). When the focused window is on a black screen, the key
  that wakes it must not reach that app. Shortcuts pass through.
- **Hotkey Ctrl+Alt+Shift+B** wakes everything and pauses for 1 hour.
- **Pause** for 1 hour by default, other lengths, or indefinitely, from the tray/panel menu.
- **Standby once black** (optional, per screen). Offer only the methods a monitor supports:
  1. **DDC/CI power off:** VCP `D6`, mode from settings, default 4.
  2. **Switch to an empty input:** VCP `60`, input from settings; switch back on wake.
  3. **Disconnect the output:** a temporary change that is not saved as the user's layout. Restore
     the exact earlier layout on wake.
- **Standby tester.**
  - **Lookup:** shows what the monitor's capabilities string says it supports.
  - **Test:** tries a method for a few seconds, undoes it, and asks the user "did it go dark?" and
    "did it come back?" (y/n).
  - Saves results per monitor as `works`, `stayed-on` or `no-wake`. A method that worked can be
    chosen even if the monitor doesn't list it ("Use this method").
- **Settings window:**
  - Dark mode.
  - A **monitor map** showing each screen's live state: lit blue when on, black when blacked out,
    blending during the fade.
  - Per-screen controls: enabled, timeout, fade, PC/per-screen idle, standby method. Methods that
    tested as working are labelled "(tested: works)".
- **Crash safety:**
  - Record every monitor put in standby (`standbyActive`). On the next start, undo it.
  - Restore the pointer on exit or crash.
  - A watchdog for a frozen main loop.
- **Single instance.** Launching it again opens settings. `--exit` asks the running copy to undo
  standby, wake its screens, and quit. It waits until that's done.
- **Flags:** `--open`, `--exit`, `--diag`, `--log`, `--settings <file>`.
- **Monitor identity:** EDID maker + serial, falling back to the connector. Saved entries follow a
  monitor to a new port.

### What the user explicitly does *not* want

- No mouse jiggler and no fake input of any kind.
- No skipping blackout because a game or fullscreen app is running. Pause covers that.
- No notifications or toasts unless something is actually wrong. A Windows build that popped a
  notification about "mouse report wakeups" annoyed the user.

## The platform: check first, then design

Ubuntu 26.04 runs **GNOME on Wayland** and, as far as I know, no longer ships a GNOME Xorg session.
Check before designing anything:

```bash
echo $XDG_SESSION_TYPE $XDG_CURRENT_DESKTOP; gnome-shell --version
nvidia-smi; cat /sys/module/nvidia_drm/parameters/modeset
ls /sys/class/drm/; ls /dev/i2c-*
```

The GPU is an RTX 4090. Expect the proprietary NVIDIA driver.

**Why Wayland changes the design.** A normal Wayland app *cannot*:

- Keep a window always on top.
- Put a window on a chosen monitor reliably and cover the top bar.
- Read global input or the pointer position when it doesn't have focus.
- Hide the pointer globally.
- Install a keyboard hook.

Most of the Windows design (Raw Input, `WH_KEYBOARD_LL`, `SetSystemCursor`, topmost forms) has no
counterpart for an ordinary app.

### Recommended architecture: a GNOME Shell extension plus small helpers

The compositor is the only place that can do all of this reliably, so the core should be a **GNOME
Shell extension** (GJS, ES modules). Check which shell version is installed and use that version's
extension API docs (gjs.guide).

| Need | In the extension |
|---|---|
| Black overlay per monitor, above everything, top bar included | A `St.Widget`/`Clutter.Actor` per monitor added with `Main.layoutManager.addTopChrome` (or `uiGroup` at the top), sized to `Main.layoutManager.monitors[i]` |
| Fade | Clutter `ease()` on the actor's opacity |
| Input anywhere / PC idle | `global.backend.get_core_idle_monitor()` (Meta.IdleMonitor): `add_idle_watch` and `add_user_active_watch` |
| Which screen is in use | `global.get_pointer()` for the pointer; `global.display.focus_window.get_monitor()` for the focused window |
| Movement threshold | Poll the pointer position on the tick and ignore moves under the threshold. The idle monitor alone can't tell jitter from real movement, so the threshold check has to happen here |
| Hide the pointer | `global.backend.get_cursor_tracker()` / `Meta.CursorTracker` pointer visibility; or make the overlay reactive with a blank cursor |
| Swallow the wake key | Make the overlay reactive and grab key events while a black screen has focus (`Main.pushModal` or a stage `captured-event` handler). Let modifier shortcuts through |
| Hotkey | `Main.wm.addKeybinding` with a GSettings key |
| Panel menu (the tray) | `PanelMenu.Button` / a Quick Settings toggle with a menu: pause times, settings, Identify |
| Settings window | `prefs.js` (GTK4 + libadwaita), with a `Gtk.DrawingArea` for the monitor map |
| Disconnect an output | The `org.gnome.Mutter.DisplayConfig` D-Bus API: `GetCurrentState`, then `ApplyMonitorsConfig` with method **1 (temporary)** so the change isn't saved to `monitors.xml`. Restore by re-applying the saved state. `gdctl` (GNOME 48+) can help explore it |
| DDC/CI | Spawn `ddcutil` asynchronously (`Gio.Subprocess`), **one command at a time** through a queue (see below) |
| Game controllers | Mutter doesn't count gamepads as activity. Read `/dev/input/js*` or the evdev joystick devices (check they're readable via udev `uaccess`) from a small helper or with async Gio reads, and treat any change as input |

Things that are different on Linux:

- **Shell crashes log you out.** An extension bug can crash gnome-shell, and on Wayland that ends
  the whole session. Develop and test in a nested/devkit shell first. On recent GNOME that's
  `dbus-run-session gnome-shell --devkit` (older: `--nested --wayland`); check which one the
  installed version supports. Watch `journalctl -f -o cat /usr/bin/gnome-shell` for errors.
- **Prefs runs in a separate process.** For live state (which screens are black, the fade level)
  in the monitor map, the extension needs to publish it, e.g. a GSettings key it writes or a small
  D-Bus interface. The same channel can carry the standby tester's "do this test now" requests,
  since DDC and layout changes should be done by the extension's queue, not by prefs.
- **Settings storage.** GSettings is the norm for extensions. The per-screen list and tester
  results fit as JSON strings or `a{sv}`. Keep the same fields and meanings as the Windows ini
  (below) so the two are easy to compare. Copying settings between the two OSes isn't required.
- **`--exit` / single instance** become the extension's enable/disable plus a D-Bus method or
  keybinding. `disable()` must undo standby, wake screens and restore the pointer, the same
  guarantee `--exit` gives on Windows. It runs on lock screen, logout and extension updates too.
- **Lock screen.** Decide what happens when the session locks: at minimum, nothing may stay
  disconnected or on another input in a way the user can't undo without the extension.

If inspection shows something different (for example an X11 session is available after all, or the
desktop isn't GNOME), stop and tell the user before choosing another design. On X11 a standalone
app (Python/GTK or Rust) would be possible, but it would break on the default session.

### DDC/CI on Linux

- Install `ddcutil`. It needs the `i2c-dev` module loaded, and the user needs access to
  `/dev/i2c-*`. The package's udev rules usually handle that; check `ddcutil detect` as the user,
  not root.
- **NVIDIA proprietary driver:** if `ddcutil detect` can't reach monitors, ddcutil's docs
  (ddcutil.com/nvidia) suggest
  `options nvidia NVreg_RegistryDwords=RMUseSwI2c=0x01;RMI2cSpeed=100` in `/etc/modprobe.d/`, then a
  reboot. That's a system change: ask the user first.
- Address monitors by `--bus N` (or by `--sn`), never by display number, since numbers change.
  Match a bus to a Mutter monitor by EDID (ddcutil detect prints maker, model and serial;
  `/sys/class/drm/card*-*/edid` has the raw EDID).
- **One DDC command at a time, in order.** Windows uses a single background thread. On Linux, use a
  queue that starts the next `ddcutil` call only after the previous one exits, so "switch back"
  can never land before "switch away". Each call can take a second or more. Never block the shell's
  main loop on one.
- **Waking:** always send "on" (D6=1) at least twice. The Windows version's `PowerOnVerified` does
  this because a sleeping monitor may miss the first command.
- Useful commands: `ddcutil detect`, `ddcutil --bus N capabilities`, `ddcutil --bus N getvcp D6`,
  `ddcutil --bus N getvcp 60`, `ddcutil --bus N setvcp 60 0x11`.

## The monitors (firmware quirks, true on any OS)

The user's settings on Windows, for reference:

| Monitor | EDID id (maker:serial) | Timeout | Idle | Standby |
|---|---|---|---|---|
| ASUS ROG XG32UCWG (4K OLED, main) | `AUS:W3LMQV021631` | 60 s | per-screen | switch input to `0x11` (HDMI 1) |
| ASUS VG248 | `ACI:DBLMQS085182` | 30 min | per-screen | DDC/CI off, mode 4 |
| ASUS VG248 | `ACI:E9LMQS111461` | 30 min | per-screen | DDC/CI off, mode 4 |
| NVIDIA G-SYNC monitor (241910 / `NVDFFFE`) | `NVD:ASNbqGorAWjd` | 30 min | PC | disconnect the output |

All four fade over 10 s. The README's quirks section calls the empty input "HDMI 2", but the saved
setting is `0x11` (HDMI 1). Confirm with the user which input is empty before relying on either.

### ASUS XG32UCWG (OLED)

- Its capabilities list power modes `D6(01 05)` only.
- **Never send D6=5.** It's a hard power-off that only the physical power button undoes. D6=1, the
  Windows monitor-power message and a display reset all failed to wake it.
- D6=2, 3 and 4 are ignored. The screen stays on.
- Its power reading says "on" even when it's off. Don't trust it.
- **Switching its input (VCP 60) to an empty one works as standby.** It switched back over
  DisplayPort, including after a 3-minute stay. This is the method the user uses.
- **FALCON:** while it's on another input (e.g. HDMI 1), DDC/CI answers come from a generic
  firmware that identifies as `model(FALCON)` and lists power modes and inputs it doesn't have.
  ddcutil issues #657 and #395 show the same string on MSI and Samsung monitors, probably the
  Novatek scaler's generic identity. Compare the capabilities model with the EDID model and ignore
  a mismatched answer. On Windows this is `DdcInfo.Mismatch`; it skips "switch input away" too when
  the current input isn't one the monitor lists.
- It has a fourth input `0x1A` that no table names (probably USB-C).

### ASUS VG248 (two of them)

- D6=4 (standard off) works. It takes **3-4 s** to answer after waking, so retry.
- ddcutil's wiki says the similar VS248 accepts input changes only from the active input. ddcutil
  issue #381 has an unresolved "VG248: invalid display" report. If one doesn't answer on Linux,
  that may be why; try ddcutil's `--sleep-multiplier`.

### NVIDIA G-SYNC monitor (hardware G-SYNC module)

- It answers DDC/CI (brightness works) but has **no power or input control.** D6=2, 3, 4 and 5 all
  tested "stayed on".
- **Disconnecting it from the layout works as standby** (tested on Windows, method 3). On Linux,
  the equivalent is turning the output off through Mutter's DisplayConfig, method 1 (temporary).
  Not yet tested on Linux.
- ddcutil issue #583: some first-generation G-SYNC monitors don't answer DDC at all on Linux. If so,
  nothing is lost, since disconnect is the method anyway.

## Safety rules for testing on the user's PC (learned the hard way)

1. **Ask the user what the screen did.** Software can't tell whether a monitor really turned off
   or came back. The XG32UCWG reports "on" while off. The user called out guessing ("you getting
   kind of assumey"). Ask "did it go dark? did it come back?" and wait.
2. **Never leave a monitor in standby without a way back.** On Windows, a test killed the running
   copy while the XG32UCWG was on HDMI 1, and the user had to walk over and switch it by hand. So:
   - Every test undoes itself (switch back, reconnect, power on) even on error: try/finally,
     timeouts.
   - Never kill or disable a running copy while `standbyActive` is non-empty. Ask it to exit
     cleanly. On Linux that's the extension's `disable()` path, and it must undo standby.
   - On the first run after a crash, undo anything recorded in `standbyActive`.
3. **Never send D6=5 to the XG32UCWG.**
4. **Use separate test settings.** Don't touch the user's real settings during tests.
5. **One instance at a time.** Stop the user's copy cleanly before testing, and start it again
   right after.
6. **Before any test that blacks out or disconnects a screen,** say which screen and what will
   happen, and make sure the hotkey works first. A black overlay with a broken wake path locks the
   user out of that screen.
7. **A shell crash logs the user out** (see above). Test extension code in a nested/devkit shell
   before loading it into the user's real session, and tell the user before enabling it there.
8. **Recovery if something sticks:**
   - An input stuck elsewhere: the monitor's own input button.
   - An output stuck off: GNOME Settings > Displays, or
     `gdctl`/`gnome-monitor-config`.
   - A shell stuck: switch to a VT with Ctrl+Alt+F3 and disable the extension with
     `gnome-extensions disable <uuid>`.

## Repo and git

- Repo: `github.com/glyphx/screen-blanker` (private). The Windows code is in `src/`. Put the Linux
  version in its own folder (e.g. `linux/`) with its own README section and build/install steps
  (`gnome-extensions pack` / install, schema compile).
- **Never add a `Co-Authored-By: Claude` line or any Claude attribution** to commits or PRs. Commit
  as the user only.
- Commit and push only when the user asks.
- The Windows SSH key isn't on the Linux side. Set up git access there with `gh auth login` or a
  new SSH key, and leave one-time codes and approvals to the user.

## Code style (same spirit as the Windows version)

- Modular, one topic per file, readable by humans and by AI agents. The Windows code splits
  `BlankerContext` by topic: activity, blanking, standby, monitors, testing, UI. Mirror that split
  so the two versions are easy to compare.
- Comments say *why*, in plain words, for a reader who doesn't know GNOME internals.
- A `--log`-style debug log (an extension setting writing to the journal or a file) and a `--diag`
  equivalent (monitors, EDIDs, ddcutil buses, capabilities) help a lot when testing monitors.

## Suggested order

1. Inspect the system (commands above). Report the session type, GNOME version, driver and
   `ddcutil detect` output to the user.
2. Lookup only: match each monitor across Mutter, EDID and the ddcutil bus. Read capabilities, VCP
   D6 and VCP 60. No changes to any monitor yet.
3. Extension skeleton in a nested shell: overlays per monitor, fade, idle, wake, hotkey, pointer
   hiding, panel menu.
4. Per-screen idle and the movement threshold. Then the wake-key swallow.
5. Standby methods, one at a time, each tested with the user watching (rules above). Input switch
   on the XG32UCWG first, then DDC off on a VG248, then the G-SYNC disconnect.
6. Prefs window: monitor map with live state, per-screen controls, standby tester.
7. Game controllers.
8. Crash and exit safety, then load it into the user's real session.
