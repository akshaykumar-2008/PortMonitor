using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PortMonitor
{
    internal sealed class PortLabels
    {
        private readonly Dictionary<string, string> labels;

        private PortLabels(Dictionary<string, string> labels)
        {
            this.labels = labels;
        }

        private static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PortMonitor", "port-labels.json");

        private static string Key(UsbPort port) =>
            port.HubId + ":" + port.PortNumber.ToString(CultureInfo.InvariantCulture);

        public string Find(UsbPort port) =>
            labels.TryGetValue(Key(port), out string label) ? label : null;

        public static PortLabels Load()
        {
            string path = DefaultPath;
            try
            {
                return Read(path);
            }
            catch (Exception error) when (IsStorageError(error))
            {
                Console.Error.WriteLine($"Could not load USB port labels from {path}. {error.Message}");
                return new PortLabels(new Dictionary<string, string>());
            }
        }

        private static PortLabels Read(string path)
        {
            try
            {
                var labels = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
                if (labels == null || labels.Values.Any(label => !IsValid(label)))
                    throw new JsonException("Invalid USB port labels.");
                return new PortLabels(labels);
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return new PortLabels(new Dictionary<string, string>());
            }
        }

        public static int Run() => Run(() => WindowsUsb.Scan(includeDeviceNames: false, includeAllProtocolFlags: false), DefaultPath);

        internal static int Run(Func<UsbSnapshot> scan, string path)
        {
            Console.WriteLine("Unplug the test device. Press Enter to take the baseline.");
            if (Console.ReadLine() == null)
                return 1;

            var empty = scan().Ports.Where(port => port.ConnectionStatusCode == 0)
                .Select(Key).ToHashSet();
            if (empty.Count == 0)
            {
                Console.Error.WriteLine("No readable empty USB ports. Check the connection with list --raw.");
                return 1;
            }

            Console.WriteLine("Plug the test device into the socket you want to label.");
            Console.WriteLine("Wait for Windows to recognize it, then press Enter.");
            if (Console.ReadLine() == null)
                return 1;

            var connected = scan().Ports.Where(port => port.ConnectionStatusCode == 1 &&
                empty.Contains(Key(port))).ToArray();
            if (connected.Length != 1)
            {
                Console.Error.WriteLine($"Detected {connected.Length} newly connected ports. Retry with one device.");
                return 1;
            }

            UsbPort port = connected[0];
            Console.Write($"Enter a label for hub {port.HubId}, port {port.PortNumber} (blank to cancel): ");
            string label = Console.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(label))
                return 0;
            if (!IsValid(label))
            {
                Console.Error.WriteLine("Use up to 80 characters without control characters.");
                return 2;
            }

            try
            {
                Save(path, port, label);
                Console.WriteLine($"Saved \"{label}\" for hub {port.HubId}, port {port.PortNumber}.");
                return 0;
            }
            catch (Exception error) when (IsStorageError(error))
            {
                Console.Error.WriteLine($"Could not save USB port labels to {path}. {error.Message}");
                return 1;
            }
        }

        private static void Save(string path, UsbPort port, string label)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var writeLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            var current = Read(path);
            current.labels[Key(port)] = label;

            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(current.labels,
                    new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private static bool IsValid(string label) =>
            !string.IsNullOrWhiteSpace(label) && label.Length <= 80 && !label.Any(char.IsControl);

        private static bool IsStorageError(Exception error) =>
            error is IOException or UnauthorizedAccessException or JsonException;
    }
}
