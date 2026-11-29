using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PortMonitor
{
    internal static class UsbDeviceNames
    {
        private const uint EnumeratePresentUsbDevices = 0x00000101;
        private const uint BufferTooSmall = 0x1A;
        private const uint StringProperty = 0x12;
        // Match whole USB devices while skipping the MI_nn child interfaces on composite devices.
        private static readonly Regex WholeDevice = new Regex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Guid DeviceProperties = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
        private static readonly PropertyKey FriendlyName = new PropertyKey(DeviceProperties, 14);
        private static readonly PropertyKey BusDescription = new PropertyKey(new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), 4);
        private static readonly PropertyKey DeviceDescription = new PropertyKey(DeviceProperties, 2);

        public static void Apply(UsbSnapshot snapshot)
        {
            if (!snapshot.Ports.Any(port => port.VendorId != null) && snapshot.ConnectedDevicesFallback.Count == 0)
                return;

            Dictionary<string, string> names = ReadPresentNames();
            foreach (UsbPort port in snapshot.Ports)
            {
                if (port.VendorId != null && names.TryGetValue($"{port.VendorId}:{port.ProductId}", out string name))
                    port.DeviceName = name;
            }
            foreach (UsbDeviceIds device in snapshot.ConnectedDevicesFallback)
            {
                if (names.TryGetValue($"{device.VendorId}:{device.ProductId}", out string name))
                    device.DeviceName = name;
            }
        }

        private static Dictionary<string, string> ReadPresentNames()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string instanceId in GetPresentInstanceIds())
            {
                Match match = WholeDevice.Match(instanceId);
                if (!match.Success)
                    continue;

                string key = $"{match.Groups[1].Value}:{match.Groups[2].Value}";
                string name = null;
                if (CM_Locate_DevNodeW(out uint devNode, instanceId, 0) == 0)
                {
                    name = ReadName(devNode, FriendlyName) ?? ReadName(devNode, BusDescription) ??
                        ReadName(devNode, DeviceDescription);
                }

                // Several attached units can share a VID:PID. Use a name only when they agree.
                if (!names.TryGetValue(key, out string existing))
                    names.Add(key, name);
                else if (!string.Equals(existing, name, StringComparison.Ordinal))
                    names[key] = null;
            }
            return names;
        }

        private static string[] GetPresentInstanceIds()
        {
            const string enumerator = "USB";
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (CM_Get_Device_ID_List_SizeW(out int length, enumerator, EnumeratePresentUsbDevices) != 0)
                    break;

                var buffer = new char[length];
                uint result = CM_Get_Device_ID_ListW(enumerator, buffer, length, EnumeratePresentUsbDevices);
                if (result == 0)
                    return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
                if (result != BufferTooSmall)
                    break;
            }
            return Array.Empty<string>();
        }

        private static string ReadName(uint devNode, PropertyKey key)
        {
            int length = 0;
            uint result = CM_Get_DevNode_PropertyW(devNode, ref key, out _, null, ref length, 0);
            if (result != BufferTooSmall || length < 2)
                return null;

            var bytes = new byte[length];
            result = CM_Get_DevNode_PropertyW(devNode, ref key, out uint type, bytes, ref length, 0);
            if (result != 0 || type != StringProperty)
                return null;

            // Keep device-supplied names on one line and remove terminal control characters.
            string name = Encoding.Unicode.GetString(bytes, 0, length).TrimEnd('\0');
            name = new string(name.Select(character => char.IsControl(character) ? ' ' : character).ToArray()).Trim();
            return name.Length == 0 ? null : name;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            public readonly Guid Category;
            public readonly uint Id;

            public PropertyKey(Guid category, uint id)
            {
                Category = category;
                Id = id;
            }
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Get_Device_ID_List_SizeW(out int length, string filter, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int length, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint CM_Locate_DevNodeW(out uint devNode, string instanceId, uint flags);

        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        private static extern uint CM_Get_DevNode_PropertyW(uint devNode, ref PropertyKey key, out uint type,
            [Out] byte[] buffer, ref int length, uint flags);
    }
}
