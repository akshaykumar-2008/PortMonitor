# Port Monitor

Port Monitor shows which USB devices are connected to a Windows 11 PC, their logical ports and their link speeds.

## Build once and run

From the project folder, build with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Rebuild after editing the source.

```powershell
dotnet build -c Release
$app = '.\bin\Release\net10.0-windows\PortMonitor.exe'
& $app
```

You can also double-click `PortMonitor.exe` in the Release folder. Type a number and press Enter to list ports, watch for changes, or label a socket. After a command finishes, the menu appears again. Use Ctrl+C to stop watching and return to the menu, or select `0` to exit.

To skip the menu, pass a command directly, such as `& $app list` or `& $app watch`. Launching the executable directly skips the SDK's build check. The following commands use the same PowerShell session.

The default list puts connected devices and problem ports first and summarizes empty ports on one line per hub. Connected devices use Windows-reported names when the vendor and product ID has an unambiguous match. Otherwise, the vendor and product ID is shown. Hub numbers simplify the display within a run. Use `--raw` to see the underlying hub and device IDs when comparing separate runs.

Link speeds describe the connection mode and are separate from file transfer rates. Port numbers are local to each hub. One physical socket can appear as separate logical ports for USB 2 and SuperSpeed. The JSON output omits full device paths and device serial numbers.

If Windows denies hub access, the CLI reports the error and shows connected device IDs where possible. This fallback has no socket or speed information. Exit code 1 means no hub port data could be read.

## Open the desktop dashboard

Choose option `9` in the menu or run `& $app ui`. The Windows dashboard shows USB port status, socket labels, device names, link speeds and recent connection events. It refreshes every second. Uncheck **Live updates** to pause polling. **Refresh** still takes a snapshot while paused.

Use **Dark mode** in the toolbar to switch the dashboard and transfer-speed windows between light and dark. PortMonitor saves your choice for the next launch.

The dashboard also watches the 3.5 mm playback jack when the audio driver reports presence detection. After a USB or audio event appears, choose **Save log** and pick where to save the CSV. It exports the latest 200 dashboard events in chronological order. Audio rows identify the jack in the socket label column. Use `watch --save` to record a full USB session continuously.

### Live transfer speed

Use the speed unit selector in the storage, tethering, or tethering diagnostics window. **MB/s** displays MiB/s (1,048,576 bytes per second). **mbps** displays decimal megabits per second. The diagnostics chart and CSV use the selected unit.

In the dashboard, open **Transfer speed → Storage drive** and select the letter of your USB drive. The window updates read and write rates about once a second using Windows logical disk counters. Copy a file to or from the drive to see the rates change. These counters cover all processes using the selected drive and can be affected by caching.

For USB tethering, turn it on on your phone, open **Transfer speed → USB tethering**, and select the adapter Windows added for the phone. It may appear as Ethernet with a description such as Remote NDIS. The window estimates download and upload rates from bytes received and sent on that adapter between samples. File transfers to a phone in Explorer, audio, and other USB activity are outside those counters.

Open **Transfer speed → Tethering diagnostics** to compare adapter throughput and USB connection changes. Select the phone's USB port and Windows adapter, then choose **Start**. The chart shows up to three minutes and marks the port's observed connections in green and disconnects in red. **Export CSV** saves all readings from the current session. Blank rates indicate unavailable readings or a new baseline. Zero traffic alone does not confirm an internet outage.

#### How incident detection works

1. **USB and adapter state.** About once a second, PortMonitor reads the selected hub and port from Windows and checks whether the selected network adapter is up. It also calculates throughput from the difference between the adapter's byte counters in consecutive samples.
2. **Internet reachability.** About every four seconds, while the adapter is up and the USB port is not known to be empty, PortMonitor attempts TCP connections to `1.1.1.1:443` and `8.8.8.8:443`. It binds both sockets to the selected adapter's IPv4 address and sets the Windows outgoing interface index with `IP_UNICAST_IF`. If the binding fails or the adapter has no usable IPv4 address, the check is unavailable. The app sends no DNS query, HTTP request, or file data.
3. **Incident and recovery.** An empty USB port or a down adapter is recorded as soon as it is observed. If both TCP targets fail twice in a row, PortMonitor records a reachability incident. The summary retains the first observed evidence and marks recovery when USB and the adapter are up and a fresh TCP check succeeds.

| Evidence | Interpretation |
| --- | --- |
| The selected USB port reports empty | Windows observed an empty port. Check the cable, socket, and phone connection. |
| USB reports connected and the adapter is down | The tethering interface is unavailable while the phone still appears on USB. |
| USB and adapter are up and both TCP targets repeatedly fail | The selected adapter could not reach those targets. The result cannot distinguish carrier trouble, a firewall, or other upstream problems. |
| TCP checks succeed while the rate is near zero | The adapter reached at least one target during the check. The connection may be idle. |

The CSV adds adapter state, TCP check results, and incident start or recovery events alongside the USB and speed readings. A blank TCP check means none ran for that sample. The timestamp and duration describe what PortMonitor observed at its sampling interval. When the relevant USB reading is missing, the report marks the incident inconclusive. TCP reachability alone does not test DNS, websites, or every internet service.

## Check headphone jack detection

Run `& $app audio-check` with wired headphones unplugged and again with them plugged in. Compare the same endpoint ID or 3.5 mm jack in both outputs. The command checks both the Windows playback endpoint state and the jack information that the audio driver exposes.

## Watch for changes

`watch` takes an initial snapshot and prints timestamped changes as it polls the USB ports every second. A device that appears before Windows reports its ID is shown as `Detecting device...`. Use `watch --raw` to see each reported status and link speed directly. Short changes between polls and changes during a read gap can be missed. Press Ctrl+C to stop.

To test with a single socket, start `watch` with a device connected. Wait for the startup message, unplug the device, wait a few seconds, and reconnect it to the same socket. Look for a change to Empty followed by a change back to Connected on the same hub and port. A phone may briefly show other USB states or change its product ID as you turn tethering back on.

### Save a watch session

Choose option `8` or run `& $app watch --save`. PortMonitor shows live changes and saves them to a new CSV in `%LOCALAPPDATA%\PortMonitor\History`. The startup message prints the full path. Press Ctrl+C to stop, then open the file in Excel.

Each row includes the time with its time zone offset, hub ID, port number, socket label, device name and IDs when available, and a description of the change. The CSV records changes observed after the initial scan.

## Label a physical USB socket

1. Run `& $app label` with your test device unplugged. Press Enter to capture the baseline.
2. Plug the device directly into the socket you want to label. Wait for Windows to recognize it, then press Enter again.
3. If exactly one previously empty logical port is now connected, type a name such as `Left USB-C` and press Enter. Leave it blank to cancel.

Run `& $app list` to see labels on connected and empty ports. Start or restart `& $app watch` to use those labels in connection events. The app saves labels in `%LOCALAPPDATA%\PortMonitor\port-labels.json` per Windows user. Assign a new name to the same logical port to rename it.

The label follows the Windows hub ID and logical port number across runs. If a socket uses separate logical ports for USB 2 and SuperSpeed, repeat the setup with a device for each speed and enter the same name. If the USB topology changes and Windows reports a different hub ID, label the socket again.

## Test USB storage read speed

Select `7` in the menu and paste the path of an existing large file on your USB drive, or run `& $app read-test 'E:\large-video.mp4'`. The app reads the file sequentially without modifying it and reports the bytes read, elapsed time, and average MB/s. Press Ctrl+C to cancel.

Choose a large file for a more stable measurement. The test reads whatever file you select, so check that its path points to the USB drive. Windows may cache file data, particularly on repeat runs. The result is the speed the app observed while reading the file. See `list` for the USB link speed.

During long reads, the progress line shows the percent read, average speed so far, and estimated time remaining. It updates about once a second while the drive is returning data. If a Windows read stalls, Ctrl+C takes effect when that read returns.

## Command reference

| Command | Result |
| --- | --- |
| `& $app list` | Show devices grouped by USB hub, with connection state, device name and link speed where available. |
| `& $app watch` | Print timestamped changes until Ctrl+C. |
| `& $app list --raw` | Show individual logical ports, hub identifiers and device vendor/product IDs. |
| `& $app watch --raw` | Show the previous and current readings for each observed change. |
| `& $app watch --save` | Show changes live and save the session to a CSV. |
| `& $app label` | Identify a logical port by plugging in a device and save a socket label. |
| `& $app read-test [file]` | Measure sequential read speed. Prompts for a path if omitted. |
| `& $app list --json` | Emit a machine-readable snapshot with port details, fallback devices and warnings. |
| `& $app --help` | Print command syntax. |
| `& $app ui` | Open the Windows dashboard. |

To view and save events at the same time in PowerShell, run:

```powershell
& $app watch | Tee-Object -FilePath ".\usb-$(Get-Date -Format yyyyMMdd-HHmmss).log"
```

## How the code works

1. **Start in `Program.cs`.** When you run `list`, `Main` validates the flags and calls `WindowsUsb.Scan` once. For the default view it requests device names and passes the result to `PortDisplay.WriteSnapshot`. For `--raw` it writes a row per port itself. For `--json` it serializes the snapshot with camel-case field names. The `watch` command hands control to `PortWatch.Run`.
2. **Read the hardware in `WindowsUsb.cs`.** `Scan` asks Windows for the available USB hub interfaces, hashes each interface path into a short hub ID, and opens the hub. It reads the number of logical ports, then calls `ReadPort` for each port, starting at 1. The Windows responses supply the connection state, link information and device IDs where available.
3. **Collect the readings.** The same file defines `UsbPort` for one logical port and `UsbSnapshot` for one timestamped scan, including its warnings. If the scan obtains no readable port data, it tries to enumerate attached device interfaces and records vendor and product IDs as `UsbDeviceIds`. Those fallback entries have no known port number.
4. **Resolve names in `UsbDeviceNames.cs`.** For readable output, `Apply` matches vendor and product IDs against devices currently registered with Windows Plug and Play. It tries the friendly name, then the bus description, then the device description. If two attached units share the same IDs but report different names, the display falls back to their IDs.
5. **Format the result in `PortDisplay.cs`.** This is where a hub ID becomes a short label such as “Hub 1”, occupied ports get individual lines, and empty ports get grouped. Both the list and watch commands use this file to turn device IDs and link information into readable text.
6. **Track changes in `PortWatch.cs`.** The first scan establishes a baseline. After each one-second wait, the watcher matches readable ports by hub ID and port number and compares their status, device IDs and link speed. Readable mode also reports a device name when it first becomes available. If a port disappears from a scan, its next reading establishes a fresh baseline. Ctrl+C ends the polling loop.
7. **Map a socket in `PortLabels.cs`.** The `label` command compares the empty ports in the baseline to the connected ports in the second scan. It saves a label only when one port matches. The readable list loads the labels when it prints a snapshot, and the readable watcher loads them when it starts. Their shared formatter appends the label to the logical port number.

### Project files

`PortMonitor.csproj` tells the .NET SDK to compile the C# files in this folder into a Windows console executable targeting `net10.0-windows`. The SDK discovers the source files automatically. The `.gitignore` keeps compiled output (`bin/`), intermediate build files (`obj/`) and Visual Studio workspace settings (`.vs/`) out of Git.
