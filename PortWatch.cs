using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace PortMonitor
{
    internal static class PortWatch
    {
        internal const string HistoryHeader = "Timestamp,Hub ID,Port,Socket label,Device name,Vendor ID,Product ID,Event";

        public static int Run(bool raw, bool save = false)
        {
            using var stop = new CancellationTokenSource();
            ConsoleCancelEventHandler cancel = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                stop.Cancel();
            };
            Console.CancelKeyPress += cancel;
            try
            {
                string historyDirectory = save ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "PortMonitor", "History") : null;
                return Run(() => WindowsUsb.Scan(includeDeviceNames: !raw, includeAllProtocolFlags: false),
                    TimeSpan.FromSeconds(1), stop.Token, raw, historyDirectory);
            }
            catch (Exception error) when (save && error is (IOException or UnauthorizedAccessException))
            {
                Console.Error.WriteLine($"Could not record USB history. {error.Message}");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancel;
            }
        }

        internal static int Run(Func<UsbSnapshot> scan, TimeSpan interval, CancellationToken stop, bool raw,
            string historyDirectory = null)
        {
            UsbSnapshot initial = scan();
            var previous = ReadablePorts(initial);
            var warnings = new HashSet<string>(initial.Warnings);
            PortDisplay.WriteWarnings(warnings, raw);
            if (previous.Count == 0)
            {
                Console.Error.WriteLine("Watch requires readable USB hub ports.");
                return 1;
            }

            var display = new PortDisplay();
            var labels = raw ? null : PortLabels.Load();
            foreach (UsbPort port in initial.Ports)
                display.HubNumber(port.HubId);

            using var historyFile = historyDirectory == null ? null : CreateHistoryFile(historyDirectory);
            using var history = historyFile == null ? null :
                new StreamWriter(historyFile, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)) { AutoFlush = true };
            if (history != null)
            {
                history.WriteLine(HistoryHeader);
                Console.WriteLine($"Saving USB events to {historyFile.Name}");
            }

            Console.WriteLine($"Watching {previous.Count} USB ports every {interval.TotalSeconds:g} s. Press Ctrl+C to stop.");
            while (!stop.WaitHandle.WaitOne(interval))
            {
                UsbSnapshot snapshot = scan();
                var current = ReadablePorts(snapshot);
                var currentWarnings = new HashSet<string>(snapshot.Warnings);
                PortDisplay.WriteWarnings(currentWarnings.Except(warnings), raw);
                warnings = currentWarnings;
                foreach (UsbPort port in snapshot.Ports)
                    display.HubNumber(port.HubId);

                foreach (var entry in current)
                {
                    UsbPort port = entry.Value;
                    if (previous.TryGetValue(entry.Key, out UsbPort before) &&
                        Changed(before, port, includeNames: !raw))
                    {
                        DateTimeOffset time = snapshot.CapturedAtUtc.ToLocalTime();
                        if (raw)
                        {
                            Console.WriteLine($"{time:yyyy-MM-dd HH:mm:ss.fff zzz} " +
                                $"hub {port.HubId} port {port.PortNumber}: {Describe(before)} -> {Describe(port)}");
                        }
                        else
                        {
                            string description = PortDisplay.DescribeChange(before, port);
                            Console.WriteLine($"{time:HH:mm:ss}  Hub {display.HubNumber(port.HubId)}, port {port.PortNumber}" +
                                PortDisplay.LabelSuffix(labels, port) + "  " + description);
                            history?.WriteLine(FormatHistoryRow(time, before, port, labels.Find(port), description));
                        }
                    }
                }
                // Re-establish the baseline after a read gap instead of inventing a transition.
                previous = current;
            }
            return 0;
        }

        private static FileStream CreateHistoryFile(string directory)
        {
            Directory.CreateDirectory(directory);
            string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string filename = $"usb-{timestamp}-{Guid.NewGuid():N}.csv";
            return new FileStream(Path.Combine(directory, filename), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        }

        internal static string FormatHistoryRow(DateTimeOffset time, UsbPort before, UsbPort port, string label, string description)
        {
            // Disconnects still need the identity from the last connected reading.
            UsbPort device = port.ConnectionStatusCode == 1 ? port : before;
            return string.Join(",", new[]
            {
                time.ToString("O", CultureInfo.InvariantCulture),
                port.HubId,
                port.PortNumber.ToString(CultureInfo.InvariantCulture),
                CsvText(label),
                CsvText(device.DeviceName),
                device.VendorId,
                device.ProductId,
                CsvText(description)
            });
        }

        internal static string CsvText(string value)
        {
            value ??= "";
            string trimmed = value.TrimStart();
            // Keep user labels and Windows device names from becoming spreadsheet formulas.
            if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]))
                value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        internal static Dictionary<(string HubId, int PortNumber), UsbPort> ReadablePorts(UsbSnapshot snapshot)
        {
            var ports = new Dictionary<(string HubId, int PortNumber), UsbPort>();
            foreach (UsbPort port in snapshot.Ports)
            {
                if (port.ConnectionStatusCode.HasValue)
                    ports[(port.HubId, port.PortNumber)] = port;
            }
            return ports;
        }

        internal static bool Changed(UsbPort before, UsbPort after, bool includeNames)
        {
            return before.ConnectionStatusCode != after.ConnectionStatusCode ||
                before.VendorId != after.VendorId || before.ProductId != after.ProductId ||
                before.LinkSpeed != after.LinkSpeed ||
                (includeNames && before.DeviceName == null && after.DeviceName != null);
        }

        private static string Describe(UsbPort port)
        {
            string device = port.VendorId == null ? "" : $" {port.VendorId}:{port.ProductId}";
            string speed = port.LinkSpeed == null ? "" : $" ({port.LinkSpeed})";
            return port.Status + device + speed;
        }
    }
}
