using System.Windows.Forms;

namespace PortMonitor
{
    internal sealed class TransferUnits : ComboBox
    {
        internal TransferUnits(bool useBytes = false)
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            AccessibleName = "Transfer speed unit";
            Width = 82;
            Items.AddRange(["MB/s", "mbps"]);
            SelectedIndex = useBytes ? 0 : 1;
        }

        internal string Unit => SelectedIndex == 0 ? "MB/s" : "mbps";

        internal double FromBytes(double bytesPerSecond) =>
            SelectedIndex == 0 ? bytesPerSecond / 1_048_576 : bytesPerSecond * 8 / 1_000_000;

        internal double FromMegabits(double megabitsPerSecond) =>
            SelectedIndex == 0 ? FromBytes(megabitsPerSecond * 1_000_000 / 8) : megabitsPerSecond;
    }
}
