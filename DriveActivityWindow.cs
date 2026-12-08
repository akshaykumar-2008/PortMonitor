using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PortMonitor
{
    internal sealed class DriveActivityWindow : Form
    {
        private readonly DriveActivity activity = new();
        private readonly Timer timer = new() { Interval = 1000 };
        private readonly TransferUnits units = new(useBytes: true);
        private readonly ComboBox drives = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 96, AccessibleName = "Drive" };
        private readonly Label reading = new() { Text = "Select your USB drive letter.", AutoSize = true, Margin = new Padding(3, 12, 3, 3) };

        internal DriveActivityWindow()
        {
            Text = "Live drive transfers";
            ClientSize = new Size(430, 165);
            MinimumSize = Size;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;

            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(16),
                FlowDirection = FlowDirection.TopDown, WrapContents = false
            };
            layout.Controls.AddRange([new Label { Text = "Drive letter", AutoSize = true }, drives,
                new Label { Text = "Speed unit", AutoSize = true }, units, reading]);
            Controls.Add(layout);

            Load += (_, _) => RefreshDrives();
            drives.DropDown += (_, _) => RefreshDrives();
            drives.SelectedIndexChanged += (_, _) =>
            {
                timer.Stop();
                if (drives.SelectedItem is not string drive)
                {
                    activity.Dispose();
                    reading.Text = "Select your USB drive letter.";
                    return;
                }
                if (!activity.Start(drive))
                {
                    reading.Text = "Windows transfer counters are unavailable for this drive.";
                    return;
                }
                reading.Text = "Sampling transfer activity…";
                timer.Start();
            };
            timer.Tick += (_, _) =>
            {
                reading.Text = activity.TrySample(out double read, out double write)
                    ? $"Read  {units.FromBytes(read):F2} {units.Unit}     Write  {units.FromBytes(write):F2} {units.Unit}"
                    : "No current reading. Check that the drive is still connected.";
            };
        }

        private void RefreshDrives()
        {
            var letters = DriveInfo.GetDrives()
                .Where(drive => drive.DriveType is DriveType.Fixed or DriveType.Removable)
                .Select(drive => drive.Name.TrimEnd('\\'))
                .ToArray();
            if (letters.SequenceEqual(drives.Items.Cast<string>()))
                return;

            string selected = drives.SelectedItem as string;
            drives.Items.Clear();
            drives.Items.AddRange(letters);
            drives.SelectedIndex = Array.IndexOf(letters, selected);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                activity.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
