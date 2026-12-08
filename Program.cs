using System;
using System.Text.Json;

namespace PortMonitor
{
    public static class Program
    {
        private const string Usage = "Usage: PortMonitor [list [--raw | --json] | watch [--raw | --save] | label | read-test [file] | ui | audio-check]";

        [STAThread]
        public static int Main(string[] args) =>
            args.Length == 0 ? RunMenu() : RunCommand(args);

        private static int RunMenu()
        {
            while (true)
            {
                Console.WriteLine("""
                    PortMonitor

                    USB ports
                      1. List ports
                      2. Watch changes
                      3. Label a socket
                      8. Watch and save to CSV

                    Technical output
                      4. List ports (raw)
                      5. List ports (JSON)
                      6. Watch changes (raw)

                    Tools
                      7. Test storage read speed
                      9. Open desktop dashboard

                      0. Exit
                    """);
                Console.Write("Choose an option: ");

                string choice = Console.ReadLine()?.Trim();
                if (choice == null || choice == "0")
                    return 0;

                string[] command = choice switch
                {
                    "1" => new[] { "list" },
                    "2" => new[] { "watch" },
                    "3" => new[] { "label" },
                    "4" => new[] { "list", "--raw" },
                    "5" => new[] { "list", "--json" },
                    "6" => new[] { "watch", "--raw" },
                    "7" => new[] { "read-test" },
                    "8" => new[] { "watch", "--save" },
                    "9" => new[] { "ui" },
                    _ => null
                };

                Console.WriteLine();
                if (command == null)
                    Console.WriteLine("Enter a number from 0 to 9.");
                else
                    RunCommand(command);
                Console.WriteLine();
            }
        }

        private static int RunCommand(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
            {
                Console.WriteLine(Usage);
                return 0;
            }

            if (args.Length <= 2 && args[0] == "read-test")
                return UsbReadTest.Run(args.Length == 2 ? args[1] : null);

            bool list = args.Length > 0 && args[0] == "list";
            bool watch = args.Length > 0 && args[0] == "watch";
            bool label = args.Length == 1 && args[0] == "label";
            bool ui = args.Length == 1 && args[0] == "ui";
            bool audioCheck = args.Length == 1 && args[0] == "audio-check";
            bool raw = args.Length == 2 && args[1] == "--raw";
            bool json = args.Length == 2 && list && args[1] == "--json";
            bool save = args.Length == 2 && watch && args[1] == "--save";
            if ((!watch && !list && !label && !ui && !audioCheck) || (args.Length > 1 && !raw && !json && !save))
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
                if (audioCheck)
                    return AudioCheck.Run();
                if (ui)
                {
                    System.Windows.Forms.Application.EnableVisualStyles();
                    using var dashboard = new PortDashboard();
                    System.Windows.Forms.Application.Run(dashboard);
                    return 0;
                }
                if (watch)
                    return PortWatch.Run(raw, save);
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
