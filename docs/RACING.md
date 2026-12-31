# D200H race setup

Use one USB owner. Exit Ulanzi Studio, OpenDeck's D200H device plugin and the old D200H Desk before enabling this plugin. SimHub can stay minimized. No work runs after SimHub exits. Verify all controls while parked before using them on track.

## Before driving

The editor header identifies the installed edition. The saved layout is local to your Windows account and can differ from the built-in layout. Use **Check layout** to review app locations. The public layout shows EXE names as hints next to empty path fields. The plugin never searches the current directory or PATH for those names. Entering a relative filename blocks the button, even for an optional step. Each required launch is checked before the first app starts. Use **Skip this app if its file is missing** only for optional steps. Review the keys and targets listed when importing a layout.

## Five-minute check

1. Open **D200H → Test buttons** in SimHub. Wait for the checklist. If you see **Waiting for fresh USB events…**, release all controls and let the reader drain the queue. Press and release each button once. Check the number and highlight, then look for **Checked 13/13**. Each button needs both a press and a release in this test. The wide display is checked separately if the firmware reports input 14. While testing, page tabs can show a saved page and the panel cannot run commands.
2. On Page 3, positions 12 and 13 should be black. A plus sign is an editor control. Go to Page 2 and back to Home to check that the stats and clock do not overlap. If the panel disagrees, select **Show on panel** to upload the page again.
3. Return to Home and choose **Enable actions**. Wait for the icons. Use **SELECT GEARBOX MODE**, select a layout and check the red return arrow. Try the wide clock to open Page 2. If the wide screen emits no event, use the saved tab or bind `D200HPlugin.NextPage` to an existing wheel button.
4. Test iRacing in the foreground. Test a known safe binding twice and check the result in the game. If both **Presses** and **Shortcuts** increase by two, the plugin completed two Windows key pulses. After an interruption check **Diagnostics** before trying again. Check game focus, keyboard mappings, polling and application privileges if the game still does nothing.
5. Check every program path before using **Fire Up**. The first press starts the saved sequence. Avoid repeated launches after completion. Export the working JSON and keep it off the Windows drive for recovery.

### Choosing a binding

| Goal | Use | What confirms it |
| --- | --- | --- |
| Keep the existing racing key combinations | Keyboard shortcut | A full [Windows SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput) sequence and key release. Check the effect in the game separately. |
| Change a MOZA AB9 layout without keyboard focus | AZOM · AB9 layout | The connected AZOM plugin reports the requested profile layout. Check the shifter separately. |
| Run a named action exposed by another plugin | SimHub action | The action was requested. Check the full plugin-qualified name because the API returns no success flag. |
| Bind one push in Controls and events | SimHub input | SimHub receives a named pulse. Check the assigned command in SimHub. |
| Exit or tow in the car | Keyboard shortcut → Hold while pressed | The combination stays down while you press the button. Lifting your finger releases the keys. |
| Hold for a fixed interval | Keyboard shortcut → Timed hold | A single tap holds the combination for the selected time. |
| Hold a radio button down | Hold SimHub input | Named press and release calls. Map both sides to a hold-capable control in SimHub. |
| Require an intentional press | Hold for 0.8 s, then release to run | A short tap is skipped. A valid release starts one command or macro. The button-state property still reflects physical contact. |
| Use all physical buttons as inputs | Send all 13 button inputs to SimHub | Raw press/release pairs. They coexist with local actions even on blank positions. Leave this off unless you need both paths. |

Do not assign the same effect to a physical input, a named pulse and a shortcut simultaneously. Choose one delivery path for each effect. Only keyboard shortcuts use the foreground restriction. An app link opens a page on entry to a stable foreground app when the panel is idle. Manual page changes take precedence over a pending app link, even when the game replaces its window. Leaving the app and returning can trigger the link again. On a one-action page a macro that selects the current page still returns after the action. A macro that actually opens a different page keeps that destination.

## MOZA AB9

**Check AZOM** reads the connection and active profile. It does not change anything. The direct switch requires matching Vovania icons and ten original assignments. For edited layouts, choose **AZOM · AB9 layout** on an individual button. Use a single step. A missing plugin, incompatible build or disconnected AB9 prevents direct mode from sending a new layout request.

| Button | Default | AZOM profile | Action suffix |
| --- | --- | --- | --- |
| 1 | Shift+F1 | Sequential | Sequential |
| 2 | Shift+F2 | 5+R Layout 1 | 5R1 |
| 3 | Shift+F3 | 5+R Layout 2 | 5R2 |
| 4 | Shift+F4 | 6+R Layout 1 | 6R1 |
| 5 | Shift+F5 | 6+R Layout 2 | 6R2 |
| 6 | Shift+F6 | 7+R Layout 1 | 7R1 |
| 7 | Shift+F7 | 7+R Layout 2 | 7R2 |
| 8 | Shift+F8 | R+5 Layout | R5 |
| 9 | Shift+F9 | R+6 Layout | R6 |
| 10 | Shift+F10 | R+8 Layout | R8 |

The plugin uses the [AZOM actions](https://github.com/giantorth/AZOM/blob/f4fd56c81b0a2e7cd1d82f8b327182691e7d3b1f/Integration/SimHubRegistrar.cs#L245-L254) under `MozaPlugin.AZOM.Ab9Layout` followed by the suffix. It reads `MozaPlugin.AZOM.Ab9Connected` and `MozaPlugin.AZOM.Ab9Layout`. AZOM [sets the active profile and asks the shifter to apply it](https://github.com/giantorth/AZOM/blob/f4fd56c81b0a2e7cd1d82f8b327182691e7d3b1f/Integration/SimHubRegistrar.cs#L637-L690). A matching profile is an observation of AZOM's chosen setting. The hardware can still differ. The exact [5+R Layout 2 pattern depends on AB9 firmware](https://github.com/giantorth/AZOM/blob/f4fd56c81b0a2e7cd1d82f8b327182691e7d3b1f/Devices/Ab9GateLayouts.cs#L24-L46).

A direct action is sent once. On a mismatch, the plugin waits up to about 350 ms for the reported layout. Check the actual state before pressing again. The plugin never follows a direct attempt with a second hotkey.

## Timing and recovery

Wait for `D200HPlugin.Ready` before pressing the next page's buttons. The display has no page identifier in its button reports. Full transfers are spaced at least 1.5 seconds apart. A quick return from the gearbox page may therefore take longer than the actual upload. Taps during the transition are discarded. Buttons held across the transition need a release.

The reader continues during widget updates. After an input gap over 150 ms it cancels pending holds, discards uncertain events and waits until the queue is empty. A malformed button report or a late duplicate press can also cancel a confirmation. Aim for one full second before releasing a guarded button. An immediate repeated down report restarts the 800 ms minimum. The ten-second maximum still starts at the first down.

For shortcuts and macros, the time budget before the first action is 500 ms. A deliberate delay step adds its configured length. Waiting for file checks, SimHub registration, the keyboard or a worker thread uses the budget. Selecting the current page or going Back while already at Home with no history does not count as an action. Commands that expire are skipped without replay. Once a macro starts, later steps can take longer. The plugin cannot recall a call already submitted to SimHub or Windows.

### Keyboard timing and cancellation

**Exit or tow.** The top right button on the original Home page is button 5, bound to `Alt+Ctrl+U`. Bind the same combination in the game. Use **Hold while pressed** on a single keyboard shortcut. Pressing sends key down and releasing sends key up. Lifting your finger before a queued hold begins discards it. Keep the same window and page active. A separate **Hold for 0.8 s, then release to run** setting triggers an action after release and cannot be combined with this mode.

**Fast taps.** All 31 ordinary keyboard shortcuts in Vovania use a 20 ms press and a 10 ms gap after release. These include the ten gearbox shortcuts, Thank you (`Alt+Ctrl+N`) and Sorry (`Ctrl+Alt+M`). Each tap needs a distinct press and release. Three immediately queued taps request key downs at 0, 30 and 60 ms, with the last release at 80 ms. These are scheduling targets. Hardware, Windows and the game can add delay or miss a short pulse. Try 40 or 70 ms if necessary. Check the **Presses** and **Shortcuts** counters after three deliberate taps. The game controls chat delivery.

**Release protection.** A change of foreground window or page, disconnect, test mode, shutdown, an invalid button report or a USB reader stall interrupts long keyboard holds. A late duplicate down more than 150 ms after the preceding down for the same physical hold cancels it. A physical hold ends after 60 seconds even without an up event. If you release a modifier that was already down on the physical keyboard, the plugin releases its own keys. While a dedicated keyboard hold is active, other keyboard commands are skipped. A macro reaching another shortcut during a long hold stops at that step. No shortcut is replayed on release.

**Timed hold** keeps the keys down for the chosen interval, even if you release the panel button early. Use the physical mode if you want to stop by lifting your finger.

**Per-button adjustment.** Under **Press mode → Tap**, choose **Key press duration** and save the layout. New shortcuts and switches from a hold to Tap start at 20 ms. Older macros without a duration retain their 70 ms presses. Durations above 20 ms use a 25 ms gap. The next shortcut waits only for any time left in the gap.

**Keyboard checks.** The plugin checks physical keys after preparing the input and obtaining permission to dispatch it. A normal Shift+F1 uses the same number of keyboard state reads as before. If you are holding a required modifier, the plugin rechecks the keys and sends only the missing part of the chord. A conflicting modifier or an unstable sample blocks that shortcut. Windows does not provide an atomic check-and-send operation. Avoid changing keys at the instant you press a panel button.

A single gearbox shortcut or direct AB9 command followed immediately by the red return arrow keeps its assignment and deadline. Switching to **Test buttons**, using **Show on panel**, applying an edited profile, losing the USB connection or unloading the plugin cancels outstanding jobs. Letting go of an ordinary button does not cancel its shortcut. On cancellation after a key press, the plugin tries to release only its own keys and never replays the press. Check the game before retrying. **Check layout** clears the notice without clearing session totals.

**Record** distinguishes left and right modifiers and both Enter keys. Confirm the result before you select **Apply**. When the original Windows message is unavailable, choose **Enter** or **NumEnter** in the dialog. You can also type a binding such as `RCtrl+NumEnter` directly.

### SimHub inputs

A named hold waiting for registration is cancelled on navigation. The plugin requests a release for an active press. If an unrelated input stalls, up to two helpers can send overdue releases after 100 ms. A 60-second limit also requests a release for an input that stays down.

The plugin waits for a press callback to return before releasing the same input. A stalled callback can still delay new presses. A completely blocked SimHub or a stalled release cannot be cleared automatically. If **SlowInputCalls** or **PendingInputReleases** stays above zero after you let go, stop testing bindings and check the affected control in SimHub.

Physical Button01–13 inputs still produce their own pairs on ordinary navigation, including the navigation button. If an input release fails three times, avoid repeating the command. Open **Diagnostics → Retry releases**. Only failed releases are retried. A Windows keyboard warning lists the keys to press and release manually. The next shortcut samples their state again.

For a macro that opens an app or link before sending keys, select a target EXE under **Send shortcuts to**. If the target stays in the background, the first keyboard step times out after two seconds. A skipped optional launch keeps the original window. The standard **Fire Up** has no keyboard step.

## Diagnostics

**Diagnostics → Copy summary** captures counters for this SimHub session. No file names, full USB reports, device identifiers, assigned commands or keyboard history are included. Errors shown in the editor can be more specific than the copyable summary.

| Symptom | First check |
| --- | --- |
| Icons light up but nothing happens | Check **Test buttons** is off, **Ready** is true and another app does not own the USB interface. |
| Presses stay at zero | Use test mode. Check input reports, heartbeats, invalid key reports and the last four key fields. Zero traffic suggests a USB reader or ownership problem. Unknown frames suggest a different firmware format. |
| A button works only once | Release all controls and check **Diagnostics → Still down**. If a number remains, the plugin is waiting for its USB release and ignores repeated down events. Reconnect the panel and repeat the button test before driving. |
| Presses increase, commands do not | Check **Skipped**, **Errors**, the selected page, the foreground EXE restriction and missing steps. Presses also count empty keys, tests and input during display changes. |
| USB input gaps increase | Stop testing race commands. Check the USB connection, competing device software and long pauses on the PC. Test in **Test buttons** until every key has a clean press and release. |
| Repeated commands or missed taps | Check duplicate SimHub bindings. An immediate duplicate down never triggers another shortcut. Release the button fully before tapping again. A queued command older than 500 ms expires. Up to six taps can wait in each command queue. |
| Shortcut count rises, game ignores the command | Use the same normal privilege level for the game and SimHub where supported. Check the game window and bindings. Try 100–150 ms pulses or a supported native SimHub action. |
| A hold stays active after release | Check **SimHub releases pending**, **Failed releases** and **Slow SimHub press or release calls**. Retry only failed releases. Verify the control itself before driving. |
| Old icons or mixed widgets | Select the current page and use **Show on panel**. Each upload paints all 13 keys. Repainting the same page or changing widget mode clears the wide area before restoring the selected widget. ZIP reply counts do not verify displayed pixels. |

All dashboard properties are under `D200HPlugin.`. Useful signals include `Connected`, `Ready`, `TestMode`, `Page`, `LastButton`, `Button01` to `Button13`, `WideDisplay`, `PressCount`, `ShortcutCount`, `Pending`, `SkippedCount`, `ErrorCount`, `InputGaps`, `PendingInputReleases`, `FailedInputReleases`, `SlowInputCalls`, `KeyboardReleasePending`, `LastResult`, `AB9Requests` and `AB9ProfileMatches`.

**Keyboard diagnostics** distinguish a command from a key pulse. One macro can contain several pulses. A release failure during cancellation counts in both categories.

| SimHub property | Meaning |
| --- | --- |
| `AcceptedShortcuts` | Windows accepted every requested key-down in the batch, including pulses interrupted later. |
| `ShortcutCount` | Fully completed shortcut pulses, including release. This is the **Shortcuts** counter in the editor. |
| `InterruptedShortcuts` | An accepted pulse was cancelled before it could finish. |
| `PartialShortcuts`, `RejectedShortcuts` | Windows accepted only part of the key-down batch, or accepted none. |
| `FailedKeyReleases` | Batches with key-up events still unconfirmed after the retry limit. Follow the keyboard warning. |
| `CancelledBeforeKeys`, `CancelledAfterKeys` | Cancelled jobs with keyboard steps, split by whether Windows already accepted input from the job. A macro can be cancelled after an earlier pulse finished. |

`PendingInputReleases` counts outstanding releases including failed ones. `FailedInputReleases` counts inputs that exhausted the automatic release attempts. `SlowInputCalls` counts physical or held input operations, including registration, taking more than 500 ms. It excludes named pulses, other plugin actions and keyboard shortcuts.

## Coverage and limits

[Ulanzi Studio](https://docs.ulanzistudio.com/studio/en/tutorials/auto-switch-presets.html) links profiles to applications. Here a foreground link selects one page of the saved layout. [OpenDeck](https://github.com/nekename/OpenDeck) supplies an independent app, plugin ecosystem, multi-actions and toggles. Its [Ulanzi driver](https://github.com/kastro5/opendeck-ulanzi-d200) handles the device. D200H for SimHub supplies editable pages, shortcut timing, launch macros, delay steps and held controls inside the existing SimHub process.

[StreamDeckSimHubPlugin](https://github.com/pre-martin/StreamDeckSimHubPlugin) offers telemetry-driven button displays and longer press gestures in the Stream Deck ecosystem. [SimHub Control Mapper](https://github.com/SHWotever/SimHub/wiki/Control-Mapper-plugin) provides another way to bind roles. This release has no Elgato or Studio plugin host, native Control Mapper role browser, telemetry animations, per-key toggle editor or simultaneous short/long actions. It uses static icons, explicit SimHub bindings and the built-in clock or stats screen. No drivers, firmware updates, vJoy setup or external services are included.

The target model is D200H SSD210V100 with firmware 5.3.6. Shared USB IDs cover [different hardware revisions](https://github.com/lukasMega/DeckBridge/blob/main/docs/devices.mdx#ulanzi-d200). The portable tests exercise reported packet shapes and failure paths. They cannot establish compatibility with every physical revision or guarantee that a game accepts synthetic input.
