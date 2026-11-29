using System;
using System.Text.Json;

namespace PortMonitor
{
    public static class Program
    {
        private const string Usage = "Usage: PortMonitor list [--raw | --json] | watch [--raw] | label";

        public static int Main(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
            {
                Console.WriteLine(Usage);
                return 0;
            }

            bool list = args.Length > 0 && args[0] == "list";
            bool watch = args.Length > 0 && args[0] == "watch";
            bool label = args.Length == 1 && args[0] == "label";
            bool raw = args.Length == 2 && args[1] == "--raw";
            bool json = args.Length == 2 && list && args[1] == "--json";
            if ((!watch && !list && !label) || (args.Length > 1 && !raw && !json))
            {
                Console.Error.WriteLine(Usage);
                return 2;
            }

            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("USB discovery requires Windows.");
                return 1;
            }

            UsbSnapshot snapshot;
            try
            {
                if (watch)
                    return PortWatch.Run(raw);
                if (label)
                    return PortLabels.Run();

                snapshot = WindowsUsb.Scan(includeDeviceNames: !raw && !json, includeAllProtocolFlags: json);
            }
            catch (InvalidOperationException error)
            {
                Console.Error.WriteLine(error.Message);
                return 1;
            }

            if (json)
            {
                Console.WriteLine(JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = true
                }));
            }
            else if (raw)
            {
                Console.WriteLine("{0,-16} {1,4}  {2,-27} {3,-18} {4}", "HUB", "PORT", "STATUS", "LINK", "VID:PID");
                foreach (UsbPort port in snapshot.Ports)
                {
                    Console.WriteLine("{0,-16} {1,4}  {2,-27} {3,-18} {4}",
                        port.HubId, port.PortNumber, port.Status, port.LinkSpeed ?? "-",
                        port.VendorId == null ? "-" : port.VendorId + ":" + port.ProductId);
                }
                foreach (string warning in snapshot.Warnings)
                    Console.Error.WriteLine(warning);
                if (snapshot.ConnectedDevicesFallback.Count > 0)
                {
                    Console.WriteLine("Connected device IDs (VID:PID, port unknown):");
                    foreach (UsbDeviceIds ids in snapshot.ConnectedDevicesFallback)
                        Console.WriteLine(ids.VendorId + ":" + ids.ProductId);
                }
            }
            else
            {
                PortDisplay.WriteSnapshot(snapshot);
            }

            return snapshot.HasPortData ? 0 : 1;
        }
    }
}
