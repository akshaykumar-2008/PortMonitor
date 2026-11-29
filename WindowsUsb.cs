using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace PortMonitor
{
    public sealed class UsbSnapshot
    {
        public DateTimeOffset CapturedAtUtc { get; } = DateTimeOffset.UtcNow;
        public List<UsbPort> Ports { get; } = new List<UsbPort>();
        public List<UsbDeviceIds> ConnectedDevicesFallback { get; } = new List<UsbDeviceIds>();
        public List<string> Warnings { get; } = new List<string>();
        public bool HasPortData => Ports.Exists(port => port.ConnectionStatusCode.HasValue);
    }

    public sealed class UsbDeviceIds
    {
        public string VendorId { get; internal set; }
        public string ProductId { get; internal set; }
        internal string DeviceName { get; set; }
    }

    public sealed class UsbPort
    {
        public string HubId { get; internal set; }
        public int PortNumber { get; internal set; }
        public string Status { get; internal set; }
        public uint? ConnectionStatusCode { get; internal set; }
        public string LinkSpeed { get; internal set; }
        public byte? UsbProtocolFlags { get; internal set; }
        public byte? UsbConnectionFlags { get; internal set; }
        public bool? DeviceIsHub { get; internal set; }
        public string VendorId { get; internal set; }
        public string ProductId { get; internal set; }
        internal string DeviceName { get; set; }
        public int? Win32Error { get; internal set; }
    }

    public static class WindowsUsb
    {
        private static readonly Guid HubInterface = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        private static readonly Guid DeviceInterface = new Guid("a5dcbf10-6530-11d2-901f-00c04fb951ed");
        private static readonly Regex DeviceIds = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private const uint PresentInterfaces = 0;
        private const uint ConfigBufferSmall = 0x1A;
        private const uint GetNodeInformation = (0x22u << 16) | (258u << 2);
        private const uint GetConnectionInformation = (0x22u << 16) | (274u << 2);
        private const uint GetConnectionInformationV2 = (0x22u << 16) | (279u << 2);

        private static readonly string[] ConnectionStates =
        {
            "Empty", "Connected", "Failed enumeration", "General failure",
            "Overcurrent", "Insufficient power", "Insufficient bandwidth",
            "Hub nested too deeply", "Legacy hub", "Enumerating", "Resetting"
        };

        public static UsbSnapshot Scan(bool includeDeviceNames = false) =>
            Scan(includeDeviceNames, includeAllProtocolFlags: true);

        internal static UsbSnapshot Scan(bool includeDeviceNames, bool includeAllProtocolFlags)
        {
            var snapshot = new UsbSnapshot();
            foreach (string path in GetInterfacePaths(HubInterface))
            {
                string hubId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())), 0, 8);
                // These query IOCTLs use FILE_ANY_ACCESS. Request no read/write rights on the handle.
                using (SafeFileHandle hub = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (hub.IsInvalid)
                    {
                        snapshot.Warnings.Add(hubId + ": could not open hub (Win32 " + Marshal.GetLastWin32Error() + ").");
                        continue;
                    }

                    // USB_NODE_INFORMATION starts with a four-byte node type and a packed hub descriptor.
                    var node = new byte[76];
                    if (!Query(hub, GetNodeInformation, node, out int returned))
                    {
                        snapshot.Warnings.Add(hubId + ": could not query hub (Win32 " + Marshal.GetLastWin32Error() + ").");
                        continue;
                    }
                    if (returned < 7)
                    {
                        snapshot.Warnings.Add(hubId + ": incomplete hub response.");
                        continue;
                    }

                    int portCount = node[6]; // bNumberOfPorts
                    for (int port = 1; port <= portCount; port++)
                        snapshot.Ports.Add(ReadPort(hub, hubId, port, includeAllProtocolFlags));
                }
            }
            if (!snapshot.HasPortData)
            {
                snapshot.Warnings.Add("Hub port data is unavailable. Listing connected USB device IDs where possible.");
                try
                {
                    foreach (string path in GetInterfacePaths(DeviceInterface))
                    {
                        Match match = DeviceIds.Match(path);
                        if (match.Success)
                        {
                            snapshot.ConnectedDevicesFallback.Add(new UsbDeviceIds
                            {
                                VendorId = match.Groups[1].Value.ToUpperInvariant(),
                                ProductId = match.Groups[2].Value.ToUpperInvariant()
                            });
                        }
                    }
                }
                catch (InvalidOperationException error)
                {
                    snapshot.Warnings.Add(error.Message);
                }
            }
            if (includeDeviceNames)
                UsbDeviceNames.Apply(snapshot);
            return snapshot;
        }

        private static UsbPort ReadPort(SafeFileHandle hub, string hubId, int portNumber, bool includeAllProtocolFlags)
        {
            var port = new UsbPort { HubId = hubId, PortNumber = portNumber, Status = "Unavailable" };
            // Packed EX header (35 bytes) plus space for up to 30 endpoint pipe entries.
            var connection = new byte[35 + 30 * 12];
            connection[0] = (byte)portNumber;
            if (!Query(hub, GetConnectionInformation, connection, out int returned))
            {
                port.Win32Error = Marshal.GetLastWin32Error();
                return port;
            }
            if (returned < 35)
                return port;

            uint status = BitConverter.ToUInt32(connection, 31);
            port.ConnectionStatusCode = status;
            port.Status = status < ConnectionStates.Length ? ConnectionStates[status] : "Unknown status";

            if (status != 1 && !includeAllProtocolFlags)
                return port;

            var extended = new byte[16];
            extended[0] = (byte)portNumber;
            extended[4] = (byte)extended.Length;
            extended[8] = 0b111; // Ask about USB 1.1, 2.0, and 3.x.
            if (Query(hub, GetConnectionInformationV2, extended, out returned) && returned >= extended.Length)
            {
                port.UsbProtocolFlags = extended[8];
                port.UsbConnectionFlags = extended[12];
            }

            if (status == 1)
            {
                port.DeviceIsHub = connection[24] != 0;
                byte flags = port.UsbConnectionFlags.GetValueOrDefault();
                switch (connection[23]) // Speed in the EX response.
                {
                    case 0: port.LinkSpeed = "Low Speed"; break;
                    case 1: port.LinkSpeed = "Full Speed"; break;
                    case 2: port.LinkSpeed = "High Speed"; break;
                    case 3: port.LinkSpeed = "SuperSpeed"; break;
                    case 4: port.LinkSpeed = "SuperSpeed Plus"; break;
                }
                if ((flags & 4) != 0)
                    port.LinkSpeed = "SS Plus or higher";
                else if ((flags & 1) != 0 && connection[23] < 3)
                    port.LinkSpeed = "SS or higher";

                if (connection[4] == 18 && connection[5] == 1)
                {
                    port.VendorId = BitConverter.ToUInt16(connection, 12).ToString("X4");
                    port.ProductId = BitConverter.ToUInt16(connection, 14).ToString("X4");
                }
            }
            return port;
        }

        private static string[] GetInterfacePaths(Guid interfaceClass)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint result = CM_Get_Device_Interface_List_SizeW(out int length, ref interfaceClass, IntPtr.Zero, PresentInterfaces);
                if (result != 0)
                    throw new InvalidOperationException("Could not size the USB interface list (CONFIGRET " + result + ").");

                var buffer = new char[length];
                result = CM_Get_Device_Interface_ListW(ref interfaceClass, IntPtr.Zero, buffer, length, PresentInterfaces);
                if (result == 0)
                    return new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                if (result != ConfigBufferSmall)
                    throw new InvalidOperationException("Could not enumerate USB interfaces (CONFIGRET " + result + ").");
            }
            throw new InvalidOperationException("The USB interface list kept changing. Retry the scan.");
        }

        private static bool Query(SafeFileHandle hub, uint code, byte[] buffer, out int returned)
        {
            return DeviceIoControl(hub, code, buffer, buffer.Length, buffer, buffer.Length, out returned, IntPtr.Zero);
        }

        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        private static extern uint CM_Get_Device_Interface_List_SizeW(out int length, ref Guid interfaceClass,
            IntPtr deviceId, uint flags);

        [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern uint CM_Get_Device_Interface_ListW(ref Guid interfaceClass, IntPtr deviceId,
            [Out] char[] buffer, int length, uint flags);

        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint sharing,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle device, uint code, [In] byte[] input,
            int inputLength, [Out] byte[] output, int outputLength, out int returned, IntPtr overlapped);
    }
}
