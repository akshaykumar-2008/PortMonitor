using System;
using System.Collections.Generic;
using System.Linq;

namespace PortMonitor
{
    internal sealed class PortDisplay
    {
        private const uint Empty = 0;
        private const uint Connected = 1;
        private readonly Dictionary<string, int> hubNumbers = new Dictionary<string, int>();

        public int HubNumber(string hubId)
        {
            if (!hubNumbers.TryGetValue(hubId, out int number))
            {
                number = hubNumbers.Count + 1;
                hubNumbers.Add(hubId, number);
            }
            return number;
        }

        public static void WriteSnapshot(UsbSnapshot snapshot)
        {
            var display = new PortDisplay();
            var labels = snapshot.Ports.Count > 0 ? PortLabels.Load() : null;
            foreach (var hub in snapshot.Ports.GroupBy(port => port.HubId))
            {
                int connected = hub.Count(port => port.ConnectionStatusCode == Connected);
                var empty = hub.Where(port => port.ConnectionStatusCode == Empty)
                    .Select(port => port.PortNumber + LabelSuffix(labels, port)).ToArray();

                Console.WriteLine($"USB hub {display.HubNumber(hub.Key)}: {connected} connected, {empty.Length} empty");
                foreach (UsbPort port in hub.Where(port => port.ConnectionStatusCode != Empty))
                    Console.WriteLine($"  Port {port.PortNumber,-3}{LabelSuffix(labels, port)} {DescribePort(port)}");
                if (empty.Length > 0)
                    Console.WriteLine("  Empty ports: " + string.Join(", ", empty));
            }

            WriteWarnings(snapshot.Warnings, raw: false);
            if (snapshot.ConnectedDevicesFallback.Count > 0)
            {
                Console.WriteLine("Devices Windows can see (port unknown):");
                foreach (UsbDeviceIds ids in snapshot.ConnectedDevicesFallback)
                    Console.WriteLine($"  {ids.DeviceName ?? $"USB device ({ids.VendorId}:{ids.ProductId})"}");
            }
        }

        public static string LabelSuffix(PortLabels labels, UsbPort port)
        {
            string label = labels.Find(port);
            return label == null ? "" : $" ({label})";
        }

        public static void WriteWarnings(IEnumerable<string> warnings, bool raw)
        {
            if (raw)
            {
                foreach (string warning in warnings)
                    Console.Error.WriteLine(warning);
            }
            else if (warnings.Any())
            {
                Console.Error.WriteLine("Some USB port information is unavailable. Use --raw for details.");
            }
        }

        public static string DescribeChange(UsbPort before, UsbPort after)
        {
            if (after.ConnectionStatusCode == Empty && before.ConnectionStatusCode == Connected)
                return "Unplugged " + DeviceName(before);
            if (after.ConnectionStatusCode != Connected || !HasDeviceId(after))
                return DescribePort(after);
            if (before.ConnectionStatusCode != Connected || !HasDeviceId(before))
                return DescribePort(after);
            if (before.VendorId != after.VendorId || before.ProductId != after.ProductId)
                return $"Device changed: {DeviceName(before)} to {DeviceName(after)}{LinkDescription(after)}";
            if (before.DeviceName == null && after.DeviceName != null)
                return $"Identified {DeviceName(after)}{LinkDescription(after)}";
            return $"Link changed: {DeviceName(after)}{LinkDescription(after)}";
        }

        private static string DescribePort(UsbPort port)
        {
            if (port.ConnectionStatusCode == Connected)
            {
                return HasDeviceId(port)
                    ? $"Connected {DeviceName(port)}{LinkDescription(port)}"
                    : "Detecting device...";
            }
            if (port.Status == "Enumerating")
                return "Detecting device...";
            if (port.Status == "Failed enumeration")
                return "Windows could not identify the device";
            return port.Status;
        }

        private static bool HasDeviceId(UsbPort port)
        {
            return port.VendorId != null && port.ProductId != null;
        }

        private static string DeviceName(UsbPort port)
        {
            if (port.DeviceName != null)
                return port.DeviceName;
            string type = port.DeviceIsHub == true ? "USB hub" : "USB device";
            return HasDeviceId(port) ? $"{type} ({port.VendorId}:{port.ProductId})" : type;
        }

        private static string LinkDescription(UsbPort port)
        {
            string speed = port.LinkSpeed switch
            {
                "Low Speed" => "1.5 Mb/s link (Low Speed)",
                "Full Speed" => "12 Mb/s link (Full Speed)",
                "High Speed" => "480 Mb/s link (High Speed)",
                "SuperSpeed" => "5 Gb/s link (SuperSpeed)",
                "SS or higher" => "SuperSpeed or higher",
                "SS Plus or higher" => "SuperSpeed Plus or higher",
                null => "link speed unavailable",
                _ => port.LinkSpeed
            };
            return $" - {speed}";
        }
    }
}
