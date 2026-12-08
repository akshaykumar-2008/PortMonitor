using System;
using System.Runtime.InteropServices;

namespace PortMonitor
{
    internal sealed class DriveActivity : IDisposable
    {
        private IntPtr query;
        private IntPtr read;
        private IntPtr write;

        internal bool Start(string drive)
        {
            Dispose();
            if (PdhOpenQueryW(null, IntPtr.Zero, out query) == 0 &&
                PdhAddEnglishCounterW(query, $@"\LogicalDisk({drive})\Disk Read Bytes/sec", IntPtr.Zero, out read) == 0 &&
                PdhAddEnglishCounterW(query, $@"\LogicalDisk({drive})\Disk Write Bytes/sec", IntPtr.Zero, out write) == 0 &&
                PdhCollectQueryData(query) == 0)
                return true;

            Dispose();
            return false;
        }

        internal bool TrySample(out double readBytesPerSecond, out double writeBytesPerSecond)
        {
            readBytesPerSecond = writeBytesPerSecond = 0;
            const uint formatDouble = 0x200;
            if (query == IntPtr.Zero || PdhCollectQueryData(query) != 0 ||
                PdhGetFormattedCounterValue(read, formatDouble, IntPtr.Zero, out CounterValue readValue) != 0 ||
                PdhGetFormattedCounterValue(write, formatDouble, IntPtr.Zero, out CounterValue writeValue) != 0 ||
                readValue.Status > 1 || writeValue.Status > 1)
                return false;

            readBytesPerSecond = Math.Max(0, readValue.Value);
            writeBytesPerSecond = Math.Max(0, writeValue.Value);
            return true;
        }

        public void Dispose()
        {
            if (query == IntPtr.Zero)
                return;
            PdhCloseQuery(query);
            query = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct CounterValue
        {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Value;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint PdhOpenQueryW(string source, IntPtr data, out IntPtr query);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr data, out IntPtr counter);

        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out CounterValue value);

        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
}
