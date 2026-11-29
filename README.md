# Port Monitor

Port Monitor is a Windows 11 CLI prototype for a hardware-independent USB port monitor. It uses Windows USB hub APIs to list logical ports, connection state, link speed category, and device vendor and product IDs. JSON output includes the raw status and USB protocol flags when Windows exposes them.

## Run

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), open a terminal in this directory, and run:

```powershell
dotnet run -- list
dotnet run -- watch
dotnet run -- list --raw
dotnet run -- watch --raw
dotnet run -- list --json
```

For a quick trial with PowerShell 7.6, you can compile and run the same source from this directory:

```powershell
Add-Type -Path .\WindowsUsb.cs,.\UsbDeviceNames.cs,.\PortLabels.cs,.\PortDisplay.cs,.\PortWatch.cs,.\Program.cs
[PortMonitor.Program]::Main([string[]]@('list'))
```

The default list puts connected devices and problem ports first and summarizes empty ports on one line per hub. Connected devices use Windows-reported names when the vendor and product ID has an unambiguous match. Otherwise, the vendor and product ID is shown. Hub numbers simplify the display within a run. Use `--raw` to see the underlying hub and device IDs when comparing separate runs.

Link speeds describe the connection mode and are separate from file transfer rates. Port numbers are local to each hub. One physical socket can appear as separate logical ports for USB 2 and SuperSpeed. The JSON output omits full device paths and device serial numbers.

If Windows denies hub access, the CLI reports the error and shows connected device IDs where possible. This fallback has no socket or speed information. Exit code 1 means no hub port data could be read.

## Watch for changes

`watch` takes an initial snapshot and prints timestamped changes as it polls the USB ports every second. A device that appears before Windows reports its ID is shown as `Detecting device...`. Use `watch --raw` to see each reported status and link speed directly. Short changes between polls and changes during a read gap can be missed. Press Ctrl+C to stop.

To test with a single socket, start `watch` with a device connected. Wait for the startup message, unplug the device, wait a few seconds, and reconnect it to the same socket. Look for a change to Empty followed by a change back to Connected on the same hub and port. A phone may briefly show other USB states or change its product ID as you turn tethering back on.

## Test physical socket mapping

1. Run `list` with a USB drive unplugged.
2. Plug it into one socket and run `list` again. Look for an entry that changed from Empty to Connected, with the drive's VID:PID.
3. Move the same drive to another socket and check the change again.
4. Repeat on a second Windows PC or through a hub. A hardware report should include Windows version, controller model, device type, and whether the observed changes matched the physical moves.

## Label a physical USB socket

1. Run `dotnet run -- label` with your test device unplugged. Press Enter to capture the baseline.
2. Plug the device directly into the socket you want to label. Wait for Windows to recognize it, then press Enter again.
3. If exactly one previously empty logical port is now connected, type a name such as `Left USB-C` and press Enter. Leave it blank to cancel.

Run `dotnet run -- list` to see labels on connected and empty ports. Start or restart `dotnet run -- watch` to use those labels in connection events. The app saves labels in `%LOCALAPPDATA%\PortMonitor\port-labels.json` per Windows user. Assign a new name to the same logical port to rename it.

The label follows the Windows hub ID and logical port number across runs. If a socket uses separate logical ports for USB 2 and SuperSpeed, repeat the setup with a device for each speed and enter the same name. If the USB topology changes and Windows reports a different hub ID, label the socket again.

## Requirements and first build

Use Windows 11 and the .NET 10 SDK. The SDK includes the compiler and runtime. Run these commands from the folder containing `PortMonitor.csproj` after cloning or extracting the source.

```powershell
dotnet --list-sdks
dotnet build
dotnet run --no-build -- list
```

Look for a 10.0.x entry in the SDK list. The project uses Windows system APIs and has no third-party package dependencies.

## Command reference

| Command | Result |
| --- | --- |
| `dotnet run -- list` | Show devices grouped by USB hub, with connection state, device name and link speed where available. |
| `dotnet run -- watch` | Print timestamped changes until Ctrl+C. |
| `dotnet run -- list --raw` | Show individual logical ports, hub identifiers and device vendor/product IDs. |
| `dotnet run -- watch --raw` | Show the previous and current readings for each observed change. |
| `dotnet run -- label` | Identify a logical port by plugging in a device and save a socket label. |
| `dotnet run -- list --json` | Emit a machine-readable snapshot with port details, fallback devices and warnings. |
| `dotnet run -- --help` | Print command syntax. |

To view and save events at the same time in PowerShell, run:

```powershell
dotnet run --no-build -- watch | Tee-Object -FilePath ".\usb-$(Get-Date -Format yyyyMMdd-HHmmss).log"
```

## Codebase structure

| File | Responsibility |
| --- | --- |
| `PortMonitor.csproj` | Defines the Windows console executable and .NET target. |
| `Program.cs` | Parses arguments and dispatches snapshot, JSON and watch output. |
| `WindowsUsb.cs` | Enumerates USB hubs, queries ports and builds snapshots, including fallback discovery. |
| `UsbDeviceNames.cs` | Looks up Windows Plug and Play names for connected USB devices. |
| `PortDisplay.cs` | Formats readable summaries, link speeds and connection events. |
| `PortWatch.cs` | Polls snapshots, compares readings and handles cancellation. |
| `PortLabels.cs` | Compares baseline and post-plug snapshots, saves the label, and looks it up by hub ID and port number. |

### Follow one USB device through the code

1. **Start in `Program.cs`.** When you run `list`, `Main` validates the flags and calls `WindowsUsb.Scan` once. For the default view it requests device names and passes the result to `PortDisplay.WriteSnapshot`. For `--raw` it writes a row per port itself. For `--json` it serializes the snapshot with camel-case field names. The `watch` command hands control to `PortWatch.Run`.
2. **Read the hardware in `WindowsUsb.cs`.** `Scan` asks Windows for the available USB hub interfaces, hashes each interface path into a short hub ID, and opens the hub. It reads the number of logical ports, then calls `ReadPort` for each port, starting at 1. The Windows responses supply the connection state, link information and device IDs where available.
3. **Collect the readings.** The same file defines `UsbPort` for one logical port and `UsbSnapshot` for one timestamped scan, including its warnings. If the scan obtains no readable port data, it tries to enumerate attached device interfaces and records vendor and product IDs as `UsbDeviceIds`. Those fallback entries have no known port number.
4. **Resolve names in `UsbDeviceNames.cs`.** For readable output, `Apply` matches vendor and product IDs against devices currently registered with Windows Plug and Play. It tries the friendly name, then the bus description, then the device description. If two attached units share the same IDs but report different names, the display falls back to their IDs.
5. **Format the result in `PortDisplay.cs`.** This is where a hub ID becomes a short label such as “Hub 1”, occupied ports get individual lines, and empty ports get grouped. Both the list and watch commands use this file to turn device IDs and link information into readable text.
6. **Track changes in `PortWatch.cs`.** The first scan establishes a baseline. After each one-second wait, the watcher matches readable ports by hub ID and port number and compares their status, device IDs and link speed. Readable mode also reports a device name when it first becomes available. If a port disappears from a scan, its next reading establishes a fresh baseline. Ctrl+C ends the polling loop.
7. **Map a socket in `PortLabels.cs`.** The `label` command compares the empty ports in the baseline to the connected ports in the second scan. It saves a label only when one port matches. The readable list loads the labels when it prints a snapshot, and the readable watcher loads them when it starts. Their shared formatter appends the label to the logical port number.

### Project files

`PortMonitor.csproj` tells the .NET SDK to compile the C# files in this folder into a Windows console executable targeting `net10.0-windows`. The SDK discovers the source files automatically. The `.gitignore` keeps compiled output (`bin/`), intermediate build files (`obj/`) and Visual Studio workspace settings (`.vs/`) out of Git.
