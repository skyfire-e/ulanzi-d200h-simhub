# D200H for SimHub · 1.2.7 Public

[Download the Windows installer](https://github.com/skyfire-e/ulanzi-d200h-simhub/releases/download/v1.2.7/D200H-SimHub-Setup-1.2.7-Public.exe) · [Release files and checksums](https://github.com/skyfire-e/ulanzi-d200h-simhub/releases/tag/v1.2.7) · [Racing setup and diagnostics](docs/RACING.md)

A SimHub plugin for Ulanzi D200H on Windows 11 x64. SimHub manages the panel directly while it runs, including when minimized. Setup closes after installation. The plugin loads your layout from `Documents\SimHub\D200H.json` and sends its home page to the panel on start.

The plugin targets .NET Framework 4.8 and the SDK from [SimHub 9.13.15](https://github.com/SHWotever/SimHub/releases/tag/9.13.15). This is an independent plugin. See the [SimHub extensions SDK](https://github.com/SHWotever/SimHub/wiki/Plugin-and-extensions-SDKs) for the plugin interface.

## Set up the launch buttons

The built-in racing layout includes 37 button icons, 32 keyboard shortcuts and all three pages. All six launch paths are empty. File names appear only as suggestions. The game and app locations are yours to choose.

| Home button | How to enable it |
| --- | --- |
| 1 · iRacing | Choose **Locate** and select iRacingUI.exe. |
| 2 · Fire Up | Choose **Locate** for each of the four apps you want. The last SimHub step is skipped because the plugin is already running. |

You can install the plugin before choosing any files. Missing required paths disable only the affected button. No part of Fire Up starts until its required apps are configured. In SimHub, choose **Browse** on an app step, remove it or mark it **Skip this app if its file is missing**, then choose **Save and show**. Use **Check layout** to review your settings.

Existing installations retain their saved layout when **Current plugin layout** is selected. Exported JSON files may contain local paths and arguments. Review them before sharing.

## Updating from 1.2.x

Run Setup with **Current plugin layout** selected. An update without layout edits leaves both the current JSON and its previous copy intact. Setup will not clear local paths that you have already saved.

### Keyboard changes in 1.2.7

All 31 regular Vovania shortcuts now use **Tap · 20 ms**, including Thank you, Sorry and the ten gearbox shortcuts. The plugin leaves a 10 ms gap between consecutive fast taps. Each tap requires a new physical press.

| Button | Shortcut | Press mode |
| --- | --- | --- |
| Home 5 · upper right | `Alt+Ctrl+U` | **Hold while pressed**. Hold for the game's exit or tow action. Lift your finger to release. |
| Home 12 · Thank you | `Alt+Ctrl+N` | **Tap · 20 ms** |
| Home 13 · Sorry | `Ctrl+Alt+M` | **Tap · 20 ms** |
| Gearbox 1–10 | `Shift+F1` through `Shift+F10` | **Tap · 20 ms** in keyboard mode |

On older layouts, Setup and the plugin apply 20 ms to single keyboard taps on the three original Vovania pages, including previously edited tap durations. Home button 5 keeps its existing mode. The untouched original exit shortcut from versions before 1.2.6 still upgrades to **Hold while pressed**. Long holds, multi-step macros, navigation and application launches keep their behavior.

New keyboard actions start at 20 ms. To change one button, select **Keyboard shortcut → Press mode → Tap**, choose **Key press duration**, then **Save and show**. The saved duration survives restarts. Check the bindings in the game. This update leaves your in-game settings alone.

Check the exit binding while parked in a practice session. Release early to check cancellation, then hold until the game reacts. If fast taps are missed, try 40 or 70 ms. [Timing, conflicts and recovery](docs/RACING.md#keyboard-timing-and-cancellation)

### Earlier updates

Version 1.2.5 keeps a Fire Up step icon when you locate the same EXE in a new folder or change its launch arguments. A different program clears the old step icon. If an earlier version lost an icon, the editor can display it from the built-in Fire Up layout without rewriting your saved file. This requires the original button label and image, step count, step position and EXE name. A saved icon always takes priority.

Setup asks before you switch layouts or close with unsaved app locations. Choose **No** to keep editing. An unreadable layout leaves the current selection intact.

The installer, editor and Diagnostics identify the edition. When installing or importing a layout, the review also lists keyboard-only buttons, their targets and key durations. Check these assignments before approving an unfamiliar profile.

The plugin checks physical keys immediately before sending a shortcut. When a job is interrupted after Windows accepts input, check the actual state in your game before pressing again. The panel never repeats a shortcut automatically. **Check layout** clears the notice. Session counters remain available in **Diagnostics**.

The plugin measures a guarded press from the most recent USB down report. A macro can expire before its first action if the PC stalls. Intentional delay steps still work. SimHub holds have a separate release path when another input stops responding. [See the timing rules and the limits of recovery](docs/RACING.md#timing-and-recovery).

If a custom macro opens an app or URL and then types keys, set **Send shortcuts to → Choose EXE…** for that page. Without an explicit target the macro stops before opening anything. The first shortcut after an actual launch waits up to two seconds for the selected EXE to become active. Later shortcuts require that same window to stay active. No window is brought to the front by the plugin.

## Install on your gaming PC

On a fresh Windows 11 x64 installation, install [SimHub](https://www.simhubdash.com/download-2/) first. The D200H installer contains the plugin and the Vovania layout. Ulanzi Studio and an old layout file are optional. If you have customized Vovania, use **Profile → Export JSON…** before reinstalling Windows and import that file in Setup to bring your own changes back.

1. Copy `D200H-SimHub-Setup-1.2.7-Public.exe` to the PC. This file includes the plugin and the Vovania layout with its icons and actions. Export a fresh layout from Ulanzi Studio if you have changed it there. On a PC without SimHub, **Get SimHub from simhubdash.com** opens the official download page. Install SimHub, close it, then use **Find SimHub**.
2. Exit SimHub, Ulanzi Studio and D200H Desk from the system tray. If OpenDeck controls the D200H, release the panel there.
3. Double-click the installer under your Windows account. The executable is unsigned, so Windows may show a prompt. The source archive includes `CHECKSUMS.txt` to verify its SHA-256.
4. Review the selected layout. For an update, Setup selects the saved plugin layout first and checks its backup if it cannot read the current file. On a clean system, Setup selects **Built-in Vovania**. To use a Studio profile, select it under **Choose layout**. Setup searches the Ulanzi folders in local and roaming AppData. Several junctions to the same folder produce one entry when Windows can identify the folder. Distinct profiles with the same name stay separate.
5. Use **Choose layout** to select another `.ulanziDeckProfile`, `.ulanziProfile` folder, or JSON layout from D200H Desk. Setup accepts junctions to `.ulanziProfile` folders and looks through junctions in the standard Ulanzi profile paths. You can also drag an export onto the installer. A Studio profile must include a Keypad controller for D200H. If Studio names a missing home page, export the complete profile again. A filename match alone can only supply an icon from the same page. Check missing images before saving.
6. Confirm the location of `SimHubWPF.exe`. Use **Browse for EXE** for a custom installation. You can browse through a Windows junction to a valid SimHub installation on a local drive. Setup stops if a required SDK type or method is missing. If it cannot check every method, it displays a warning. Use SimHub 9.13.15 for the reference SDK. Review the paths for iRacing and the Fire Up apps. Select a warning to locate its EXE or LNK file. If an action cannot be resolved, the affected button needs a path repair before it can run.
7. For an upgrade from 1.0, review **Import from AppData**. Setup gives precedence to the newer layout in Documents when available. If the file changes while Setup is open, close and reopen Setup.
8. Select **Install plugin** or **Update plugin**. Review the app paths and arguments before confirming. Windows may prompt for permission to copy the DLL into the SimHub folder. If the DLL step fails or is canceled, Setup attempts to restore your files. If Setup reports a layout conflict after the DLL is installed, [check the recovery paths](#files-and-recovery) before opening SimHub.
9. Open SimHub and enable **D200H**. If you see no prompt, open **Settings → Plugins**. The D200H tab may appear under **Additional plugins**, depending on the SimHub version. Restart SimHub when prompted.

## First use

1. Connect one D200H by USB. In SimHub, open **D200H** and select **Test buttons**. Wait for the checklist to appear. The plugin drains earlier events at test entry and after a USB pause. Physical button presses highlight the corresponding buttons in the editor while actions are paused. Test mode stays active until you select **Enable actions** or restart SimHub.
2. Compare the panel icons with the editor. Press and release all 13 buttons. **Checked 13/13** means each one sent both edges during this test. The wide display has a separate status. To repaint a page and clear the wide widget, choose the saved page and select **Show on panel**.
3. Select **Enable actions**. The plugin enables inputs after the new page has settled. On the first page, press **SELECT GEARBOX MODE**. Page 3 should open with `Shift+F1` through `Shift+F10`, a red return arrow and two black, unassigned keys. The red arrow returns to the home page.
4. On Home, press the wide clock to open Page 2. Press the stats area on Page 2 or the wide clock on Page 3 to return home. The wide display must report a button event for this to work. A saved page tab or `D200HPlugin.NextPage` also works. **Show on panel** resends a page if you need to repaint the panel.
5. Try shortcuts in the app that should receive them. Shortcuts go to the active window. Apps running at a higher privilege level may prevent SimHub from sending keyboard input, and some games ignore simulated input.
6. Try **Fire Up** when you can open the configured apps. The macro starts them in order using the saved delays. It advances without waiting for an app to finish starting.

### Vovania layout

| Page | Buttons | Small display |
| --- | --- | --- |
| 1 · Home | 13 assignments, including iRacing, Fire Up and the gearbox page | Clock |
| 2 | 13 assignments, including a return to Home | CPU, RAM, GPU |
| 3 · Gearbox | 10 keyboard shortcuts, the red return arrow and two empty positions | Clock |

The layout includes 37 assigned buttons with icons, 32 keyboard shortcuts, three page switches and two launch buttons. The GPU indicator may show zero when system GPU counters are unavailable.

After you configure your app locations, **Fire Up** launches iRSidekickLivery, garage61-launcher, PimaxClient and sc-tuner, with four 200 ms delays. The editor shows a final SimHub step, which the plugin skips while SimHub is running. Additional presses may launch more instances of the other apps.

**MOZA AB9** uses the original ten shortcuts by default. To use direct SimHub actions, open Page 3 in the editor, select **Check AZOM**, then **Use AZOM actions** and **Save and show**. This option requires an AZOM build exposing the AB9 layout actions and properties. It changes the active AZOM profile even when the game is in the background. **Restore shortcuts** reverses the change. See the [icon mapping and failure modes](docs/RACING.md#moza-ab9).

## Configure in SimHub

- Select a button in the editor to configure it. Drag one button onto another to swap them. The **Edit** menu offers copy, paste and clear. **Clear button** also removes a missing image warning from an otherwise empty position.
- Click a saved page tab to select it in the editor and on the panel. With unsaved edits, tabs change only the draft. The header distinguishes the panel page from the page being edited. Physical navigation never moves your current edit.
- Under **Press wide display**, select a destination or **No action** for this page. **Send shortcuts to** optionally allows keyboard shortcuts only when a specific EXE is in front. **Open page when this app becomes active** links a page to an app. Both app settings use just the EXE name. No app is linked by default.
- **Record** captures left and right modifiers separately. When recording Enter, check **Enter** or **NumEnter** before applying. If Windows does not supply enough detail, choose the correct key in the dialog. Existing bindings stay unchanged.
- Under **Press mode**, choose **Tap** for 20–500 ms, **Hold while pressed** for a single shortcut that follows the physical button, or **Timed hold** for a fixed 750–5,000 ms. Use **Key press duration** to adjust a tap or timer. A physical hold can last up to 60 seconds. Changing window or page cancels a long hold. Other shortcuts pressed during a held keyboard command are skipped to avoid mixing keys.
- **Skip this app if its file is missing** applies only to that launch step. Required files and invalid commands are checked before any part of a macro runs.
- **Hold for 0.8 s, then release to run** helps prevent accidental presses. Aim for a full second. An interrupted or ambiguous hold is cancelled. It is off by default. A release before 800 ms or after 10 seconds cancels the command. A confirmed release runs one action or macro. The raw SimHub input, if enabled, also waits for confirmation.
- Choose an icon and edit the button label. The preview uses the same 64 UTF-16 unit limit as the panel packet. Longer labels are kept in the layout up to 128 units. The editor supports PNG, JPEG, BMP, ICO, TIFF and the first frame of a GIF. The limit is 8 MB, 24 MP and 8,192 pixels on either side. The editor fits images into 196 × 196 pixels with a black background. If a page exceeds the panel's capacity, the plugin reduces the color palette of the transmitted copy.
- Select **+ Add step** to add an action. Type a shortcut such as `Ctrl+Shift+S` or record it. Select an EXE or LNK to launch an app. EXE steps also accept arguments. Delays use milliseconds. Use the up and down arrows to reorder steps. A button can have up to 80 steps.
- **Go to page** switches to a page until the next switch. **Switch page for one action** returns to the previous page after an action runs. **Back** uses the page history.
- **SimHub input** creates a named pulse for **Controls and events**. Save the layout, start creating a binding in SimHub and press the physical button. **Send all 13 button inputs to SimHub** sends press and release events for `Button01` through `Button13` on every page, alongside their actions.
- **Hold SimHub input** is for controls such as push-to-talk. Use it alone on a button. It releases on button up, page change, load, test, disconnect, plugin shutdown or a 60-second timeout. Avoid binding a raw input and a local action to the same effect.
- **SimHub action** accepts a full name such as `D200HPlugin.Home`, `D200HPlugin.NextPage` or `D200HPlugin.PreviousPage`. Available actions depend on the enabled plugins. Dashboard properties include `Connected`, `Ready`, `Page`, `LastButton` and `Button01` through `Button13`, all under `D200HPlugin.`
- Use **Pages** to add, copy, reorder, rename or delete pages. The star marks the home page. Brightness applies to the whole panel. Choose **Clock** or **PC stats** for each page's small display.
- **Save and show** saves the layout and sends the selected page to the panel. SimHub starts on the home page next time. Use **Profile** to import a file, restore the previous copy, open the built-in Vovania layout or export JSON. Save to apply an imported layout.
- **Profile → Show layout folder** opens the folder containing `D200H.json` in Explorer. **Reload from disk** opens the current file as a draft when another program has changed it. Choose **Save and show** after reviewing it. Export a separate copy before discarding unsaved edits.
- The plugin validates the images and both packet variants before activating a layout. If startup reports a bad image, use **Profile → Restore previous copy** or import a known working JSON. Review the selected page before saving. Setup and the editor stop a restore if the selected backup has since changed.

The plugin also registers `Back`, `PauseActions` and `EnableActions` and exposes [command counters](docs/RACING.md#diagnostics) under `D200HPlugin.`. These controls require a running SimHub. The plugin installs no service or startup helper and does not change the D200H firmware.

## Files and recovery

| Path | Purpose |
| --- | --- |
| `<SimHub folder>\Vovania.D200H.dll` | Plugin, editor and built-in layout |
| `<SimHub folder>\Vovania.D200H.dll.previous` | Previous DLL when Setup replaces it |
| `Documents\SimHub\D200H.json` | Settings, icons and actions |
| `Documents\SimHub\D200H.previous.json` | Previous valid layout |
| `Documents\SimHub\D200H.unreadable-*.json` | Recovery copy of a layout that could not be read |

The plugin uses the Windows Documents folder for the current account, including OneDrive when configured. The `Documents\SimHub` layout folder may be a Windows junction. If an unrelated file or folder occupies the backup path, a layout backup receives a name such as `D200H.previous-*.json`. Use **Profile → Import file…** to open it.

If another program edits a file during installation, Setup checks the contents before rolling back and again after the DLL step. It leaves conflicting external edits in place. If the DLL is installed and the layouts no longer match, Setup reports a partial installation and lists the recovery paths.

Keep SimHub closed. Let sync finish, then back up the reported files outside the SimHub folder. If the original or the previous layout disappeared, look for the paths in the warning. They can include `D200H.previous-*.json` for the original, `D200H.previous.recovered-*.json` for the old backup and `D200H.requested-*.json` for the intended result. Setup reuses identical copies. If it cannot save a copy, the warning says so. Use **Choose layout → Ulanzi export or JSON…** to review the intended file and finish Setup. Check the icons and commands before confirming.

Exporting over a managed layout or backup is blocked even through another junction or hard link.

**Upgrade from 1.0.** If Documents has no saved layout, Setup offers `%LOCALAPPDATA%\Vovania\SimHub-D200H\layout.json` and copies a valid `previous.json` when the backup path is available. You can also import the legacy files through **Profile**.

To roll back the plugin, disable D200H in SimHub, exit SimHub from the system tray and remove `Vovania.D200H.dll` from its installation folder. To restore the previous plugin, rename `Vovania.D200H.dll.previous` to `Vovania.D200H.dll`. To transfer your layout to another PC, copy `D200H.json`.

Back up both JSON files before downgrading. This version reads formats 1, 2 and 3. Saving a layout with physical keyboard holds, taps below 30 ms or timed holds uses format 3. Older plugins cannot read format 3. Use your saved pre-update layout if you return to an earlier release.

If the panel does not connect, close any other software using the device and select **Show on panel**. **Diagnostics** includes the SimHub version, page transfers, `010B` replies and button presses. **Copy summary** copies a report without file names, paths or assignments. Use **Diagnostics → Retry releases** for a SimHub input that failed to release. This retries only the outstanding release. For a Windows keyboard warning, press and release the listed keys on the physical keyboard before attempting another shortcut.

### Compatibility

The plugin supports one D200H and Ulanzi Studio version 2 profile exports. It imports the selected icon state as a static image. Unsupported third-party actions, switches to other Studio profiles and dynamic Studio widgets may need replacement. The USB implementation draws on the [D200H firmware protocol](https://github.com/aleyvag/ulanzi-d200h-linux/blob/main/docs/developer/firmware-protocol.md) and [the OpenDeck D200H integration](https://github.com/kastro5/opendeck-ulanzi-d200).

The build and portable checks run on Mac. The plugin was compiled with the 9.13.15 API and the relevant signatures were compared with 9.13.11. Windows WPF, installer permissions, NTFS junctions, loading in SimHub, real USB input and the configured Windows actions require verification on the gaming PC.

The bundled preset contains filenames only. For build instructions and release checks, see [BUILD.md](BUILD.md).
