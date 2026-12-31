# Build and maintain D200H for SimHub

Users can install the plugin from the release EXE. The source archive and installer include a three-page racing layout without preconfigured application paths.

## Requirements

- Python 3.10+ and its standard library.
- .NET SDK 10 with Roslyn and .NET 10 reference assemblies for the portable tests. The release uses SDK 10.0.405 and C# 7.3.
- [.NET Framework 4.8 reference assemblies](https://www.nuget.org/packages/Microsoft.NETFramework.ReferenceAssemblies.net48/1.0.3) to build the Windows binaries. The plugin targets AnyCPU and the installer targets Windows GUI x64.
- An installed copy of [SimHub](https://www.simhubdash.com/download-2/) or its `SimHub.Plugins.dll`. The plugin targets assembly version 1.0.0.0 from SimHub 9.13.15. The source archive does not include SimHub or the Microsoft SDK.

`tools/compile.py` invokes Roslyn directly. On Windows it defaults to dotnet on PATH and the standard paths for SimHub and the .NET Framework 4.8 reference assemblies. Set the following variables for custom paths. Point `D200H_SDK` to the directory containing dotnet, sdk and packs and `D200H_NET48` to the directory containing mscorlib.dll and PresentationFramework.dll.

```powershell
$env:SIMHUB_DIR = Join-Path ${env:ProgramFiles(x86)} 'SimHub'
$env:D200H_NET48 = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$env:D200H_SDK = Join-Path $env:ProgramFiles 'dotnet'
py -3 tools\compile.py
```

Build from the root of the extracted source archive. Without arguments, the script builds the `plugin setup test check` targets in that order. Rebuild them together after changing code or resources. Setup embeds `build/Vovania.D200H.dll` and the built-in layout. Distribute `build/D200H-SimHub-Setup.exe` to install.

## Checks

The build checks the edition in `core/Model.cs` against the six launch steps in `assets/Vovania.json`. Both installer resources and the embedded DLL must use the selected preset. Rebuild the plugin before building Setup after a layout change. Keep local exports and build response files out of releases. Never publish an archive made from the Personal edition.

```powershell
dotnet build\PortableTests.dll
dotnet build\InspectRelease.dll
py -3 tools\edition.py
py -3 tools\test_edition.py
py -3 tools\preview.py
```

Run `dotnet build\PortableTests.dll --shortcuts` for the keyboard mode tests, including all 31 fast shortcuts, a three-tap burst, physical release, loss of a borrowed modifier, overlapping macros, a stopped reader, focus changes, early release and timed completion. To check 1.2.5 or 1.2.6 of the same edition, run `dotnet build\PortableTests.dll --upgrade-from <old-preset.json>` on its unedited Vovania preset or normalized layout. For the separate real-time 60-second timeout check, use `dotnet build\PortableTests.dll --hold-limit`. It uses a keyboard test double without sending keys to Windows. The upgrade check uses temporary copies. It expects exactly the new timing defaults and unchanged current and backup files.

Use `dotnet build\PortableTests.dll --edition` to check launch preflight, optional steps, local configuration, keyboard review, Fire Up step icons and cancellation of a source change in Setup. Use `dotnet build\PortableTests.dll --reliability` for the focused input, release and revision checks. Use `dotnet build\PortableTests.dll --studio <path-to-Windows-export>` for the full suite with an extra Studio profile without comparing local application paths.

`PortableTests` uses a model of the USB panel. It verifies ZIP reconstruction, icons, button edges, page navigation, named inputs, Fire Up, disconnects, transfers without an ACK, cancellation, damaged files and rollback. Racing cases cover an active keyboard during slow SimHub calls, stale commands, partial SendInput results, foreground changes, held controls, all ten AZOM action names and failure without retries. The tests use fakes for keyboard, apps, SimHub and AZOM. They use temporary files in the build and OS temp directories. Storage tests cover 1.2.x updates, concurrent backup edits, rollback conflicts, missing Studio pages and reserved export names.

`tests/Recovery122.cs` changes the captured files at the DLL step. It checks both original versions, unmodified files, interrupted restore, post-install conflicts, recovery write failures and the intended result. `tests/Regression122.cs` checks repeated USB down reports, timing before the first action, blocked SimHub inputs during use and shutdown, same-page image lookup, home page validation and SDK checks. These tests substitute callbacks for elevation and real USB operations.

Use `dotnet build\PortableTests.dll --regression123` to run the keyboard fixture and the cancellation, navigation and test-boundary regressions. The normal Shift+F1 path is checked for its original count of 12 keyboard state queries, one 20 ms pulse and no idle delay. This verifies call order and timing parameters. Wall-clock input latency still requires a Windows machine with the physical device. The full suite also covers a game replacing its foreground window, profile identity, same-name Studio entries and the Windows example export when supplied.

`InspectRelease` reads PE metadata and resources, checks the platform, interfaces and dependencies, and verifies the installer embeds the exact plugin DLL. It invokes only the portable part of the compiled plugin, as well as the portable part of the installer on x64. It writes the page packets to `build/Display-1.zip` through `build/Display-3.zip` and exports the normalized layout and gearbox labels to JSON. `tools/preview.py` combines these files into `build/D200H-SimHub.html`. Run `py -3 tools\package.py` last to build the source ZIP and record the checksums.

Optional Windows developer checks

```powershell
py -3 tools\compile.py windows meta
.\build\WindowsSmoke.exe
dotnet build\Api.dll --check "$env:SIMHUB_DIR\SimHub.Plugins.dll"
dotnet build\Api.dll "$env:SIMHUB_DIR\SimHub.Plugins.dll"
```

`WindowsSmoke.exe` checks an incomplete SDK fixture, installation paths, aliases through NTFS junctions and a hard link, and Studio page IDs. It exercises startup rejection of damaged images, shared Studio junctions, clearing a missing image, live EXE hints, revision warnings and long captions, then renders six WPF screenshots in `build`. It uses fixtures in place of SimHub and the USB panel. `Api.dll` reads public signatures from .NET assembly metadata. With `--check` it validates the required public type names, method names and parameter counts in `setup/SetupSdk.cs`. It does not test the runtime behavior of SimHub or prove full binary compatibility. Setup uses reflection-only inspection before writing files. A confirmed missing member blocks installation. Incomplete reflection results produce a warning. Both tools stay outside the release EXE. Follow the first-use steps in the README for the hardware check.

## Code

| Path | Responsibility |
| --- | --- |
| `core/Model.cs` | Formats 1–3, Vovania shortcut migration, JSON, saving, built-in layout and images |
| `core/ProfilePaths.cs` | Documents folder, 1.0 compatibility and revision checks during setup |
| `core/FileSet.cs` | File replacement, rollback, recovery copies and final layout verification |
| `core/Studio.cs` | ZIP, Studio folders and JSON import |
| `core/Commands.cs` | Path validation, shortcut parsing and macro execution |
| `core/AppPathEdit.cs`, `setup/SetupDraft.cs` | Step icon identity and unsaved application locations |
| `core/Protocol.cs` | ZIP_STORE, CRC32 and 1025-byte HID reports with a report ID |
| `core/Engine.cs` | USB lifecycle, page switching, readiness, test mode and reconnection |
| `core/PanelReader.cs` | Independent HID input, read gap detection and arming after an empty read |
| `core/Dispatch.cs`, `core/Inputs.cs` | Ordered shortcuts, SimHub calls, held inputs, expiry and cancellation |
| `core/Keyboard.cs` | Foreground and modifier checks, pulse timing, partial delivery and release |
| `core/Gearbox.cs` | Optional AZOM layout actions and profile readback |
| `core/AppRouting.cs` | Opt-in foreground app links |
| `runtime` | Windows HID, SendInput, process launch and PC stats |
| `views` | Shared panel rendering, images, import confirmation and WPF controls |
| `plugin` | IInputPlugin, IWPFSettingsV2, editor and SimHub integration |
| `setup` | Per-user installation, elevated DLL copy and layout verification |
| `tests` | Portable checks with a panel model |
| `assets` | Public layout, source image hashes, logo, icon and EXE manifest |

`assets/known.tsv` maps SHA-256 hashes of the exported images to their panel-ready PNGs. The remaining columns contain the zero-based page, button and macro step numbers. A step of −1 identifies the main button icon. New images use the local Windows decoder. Review this table, the tests and the preview template when changing the built-in layout.

### Integrations

The shortcut recorder reads [the current WPF keyboard message](https://learn.microsoft.com/dotnet/api/System.Windows.Interop.ComponentDispatcher.CurrentKeyboardMessage) only inside the recording dialog. The [extended flag in WM_KEYDOWN](https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-keydown) distinguishes keypad Enter. When WPF has no matching message the dialog requires an explicit choice.

The SimHub settings page and property registration follow the [User.PluginSdkDemo](https://github.com/SHWotever/SimHub/wiki/Plugin-and-extensions-SDKs) SDK example. For a public SDK example of inputs and events, see [Property Server](https://github.com/pre-martin/SimHubPropertyServer/blob/main/PropertyServer.Plugin/PropertyServer/PropertyServerPlugin.cs).

The [DeckBridge D200 driver](https://github.com/lukasMega/DeckBridge/blob/main/src/ts/src/devices/ulanzi/ulanzi-driver.ts) documents the clock, device query, input drain and display wake order. The plugin recognizes device-info replies without parsing or logging the identity. Input and output reports must be 1,025 bytes on the Windows consumer collection. The plugin requests a [larger HID input buffer](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_setnuminputbuffers) and reads during transfers.

A D200H input report carries no page ID. Full ZIP uploads retain the 1.5-second pacing used by the [OpenDeck device plugin](https://github.com/kastro5/opendeck-ulanzi-d200/blob/main/io.github.kastro5.ulanzi-d200.sdPlugin/d200x_plugin.py). The input guard is separate. After the last ZIP write the engine consumes events for at least 180 ms, restores the widget if needed and waits for an empty read starting at least 20 ms later. A single input thread reads independently of the connection writer. A gap over 150 ms cancels uncertain holds and requires another drain. This interval is an engineering choice to be checked on the actual firmware. Neither a read timeout nor a `010B` reply proves that the page is visible. A held key must be released before another press.

Physical keyboard holds use a per-press release event. The keyboard worker waits for that event or cancellation. During long holds it also checks the foreground window, borrowed modifiers and USB reader activity. The physical limit is 60 seconds. A late duplicate down after more than 150 ms cancels an ambiguous hold. The keyboard driver rejects an incoming key step during an active long hold, including a step from a macro that already began. An ordinary tap uses the existing single wait. The requested release gap is 10 ms after a 20 ms tap and 25 ms otherwise.

Single keyboard shortcuts and SimHub calls have separate FIFO queues, each limited to six waiting commands. The 500 ms expiry starts at the last known empty read before the edge. For a confirmed press the release is the triggering edge. SimHub input registration precedes the final freshness check. Before injection the driver rechecks its age after acquiring the keyboard lock. App macros have their own cancellation tokens and validate required paths before launch. Keyboard taps and direct AB9 selections accepted before Back keep their captured assignment and expiry. A page change cancels other pending SimHub commands and delayed controls. A running launch-only sequence can finish. Test mode, load, disconnect and shutdown cancel pending work and schedule the corresponding releases. SimHub callbacks run outside the engine lock. Each shortcut reports how many requested key presses Windows accepted and whether release completed. The dispatcher updates counters after key-up so the engine lock never extends an active keyboard pulse.

Each upload paints all 13 physical buttons. Empty buttons share an opaque black image. On connection, widget-mode changes and a resend of the current page, the engine sends a black background for the wide screen at `3_2` and restores the clock or stats after the upload settles. Navigation between different pages in the same mode leaves that screen to the firmware. The device receives display data and SimHub executes actions on the PC. The background mode and wide slot layout are documented in the [D200 protocol notes](https://github.com/edufalcao/ulanzi-deck-open/blob/main/docs/PROTOCOL.md) and [Companion's ZIP builder](https://github.com/bitfocus/companion-surface-ulanzi-stream-controller/blob/main/src/zip-builder.ts).
