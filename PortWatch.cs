using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace PortMonitor
{
    internal static class PortWatch
    {
        public static int Run(bool raw)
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
                return Run(() => WindowsUsb.Scan(includeDeviceNames: !raw, includeAllProtocolFlags: false),
                    TimeSpan.FromSeconds(1), stop.Token, raw);
            }
            finally
            {
                Console.CancelKeyPress -= cancel;
            }
        }

        internal static int Run(Func<UsbSnapshot> scan, TimeSpan interval, CancellationToken stop, bool raw)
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
                        (Changed(before, port) || (!raw && before.DeviceName == null && port.DeviceName != null)))
                    {
                        DateTimeOffset time = snapshot.CapturedAtUtc.ToLocalTime();
                        if (raw)
                        {
                            Console.WriteLine($"{time:yyyy-MM-dd HH:mm:ss.fff zzz} " +
                                $"hub {port.HubId} port {port.PortNumber}: {Describe(before)} -> {Describe(port)}");
                        }
                        else
                        {
                            Console.WriteLine($"{time:HH:mm:ss}  Hub {display.HubNumber(port.HubId)}, port {port.PortNumber}" +
                                PortDisplay.LabelSuffix(labels, port) + "  " +
                                PortDisplay.DescribeChange(before, port));
                        }
                    }
                }
                // Re-establish the baseline after a read gap instead of inventing a transition.
                previous = current;
            }
            return 0;
        }

        private static Dictionary<(string HubId, int PortNumber), UsbPort> ReadablePorts(UsbSnapshot snapshot)
        {
            var ports = new Dictionary<(string HubId, int PortNumber), UsbPort>();
            foreach (UsbPort port in snapshot.Ports)
            {
                if (port.ConnectionStatusCode.HasValue)
                    ports[(port.HubId, port.PortNumber)] = port;
            }
            return ports;
        }

        private static bool Changed(UsbPort before, UsbPort after)
        {
            return before.ConnectionStatusCode != after.ConnectionStatusCode ||
                before.VendorId != after.VendorId || before.ProductId != after.ProductId ||
                before.LinkSpeed != after.LinkSpeed;
        }

        private static string Describe(UsbPort port)
        {
            string device = port.VendorId == null ? "" : $" {port.VendorId}:{port.ProductId}";
            string speed = port.LinkSpeed == null ? "" : $" ({port.LinkSpeed})";
            return port.Status + device + speed;
        }
    }
}
