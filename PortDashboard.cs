using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PortMonitor
{
    internal sealed class PortDashboard : Form
    {
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly Button refresh = new Button { Text = "Refresh", AutoSize = true };
        private readonly Button saveLog = new Button { Text = "Save log…", AutoSize = true, Enabled = false };
        private readonly CheckBox live = new CheckBox { Text = "Live updates", Checked = true, AutoSize = true };
        private readonly CheckBox darkMode = new CheckBox { Text = "Dark mode", AutoSize = true };
        private readonly ContextMenuStrip speedMenu = new ContextMenuStrip { ShowImageMargin = false };
        private readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
        private readonly Label audioStatus = new Label
        {
            Text = "3.5 mm audio  ·  Checking…", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft
        };
        private readonly DataGridView ports = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = SystemColors.Window
        };
        private readonly ListBox events = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
        private readonly PortDisplay display = new PortDisplay();
        private readonly Func<UsbSnapshot> scan;
        private Dictionary<(string HubId, int PortNumber), UsbPort> previous = new();
        private Dictionary<(string EndpointId, uint Number), bool> previousJacks = new();
        private (string Port, string Label, string Status, string Device, string Speed)[] displayedRows = [];
        private bool scanning;

        internal PortDashboard(Func<UsbSnapshot> scan = null)
        {
            this.scan = scan ?? (() => WindowsUsb.Scan(includeDeviceNames: true, includeAllProtocolFlags: false));
            Text = "PortMonitor";
            ClientSize = new Size(960, 600);
            MinimumSize = new Size(620, 380);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;
            Padding = new Padding(16);

            var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
            live.Margin = new Padding(12, 7, 3, 3);
            darkMode.Margin = live.Margin;
            var transferSpeed = new Button { Text = "Transfer speed ▾", AutoSize = true, AccessibleName = "Transfer speed menu" };
            speedMenu.Items.Add("Storage drive…", null, (_, _) =>
            {
                using var window = new DriveActivityWindow();
                DashboardTheme.Apply(window, darkMode.Checked);
                window.ShowDialog(this);
            });
            speedMenu.Items.Add("USB tethering…", null, (_, _) =>
            {
                using var window = new NetworkActivityWindow();
                DashboardTheme.Apply(window, darkMode.Checked);
                window.ShowDialog(this);
            });
            transferSpeed.Click += (_, _) => speedMenu.Show(transferSpeed, new Point(0, transferSpeed.Height));
            speedMenu.Items.Add("Tethering diagnostics…", null, (_, _) =>
            {
                using var window = new TetheringDiagnosticsWindow(this.scan);
                DashboardTheme.Apply(window, darkMode.Checked);
                window.ShowDialog(this);
            });
            toolbar.Controls.AddRange([refresh, saveLog, transferSpeed, live, darkMode]);

            ports.Columns.Add("port", "Hub / port");
            ports.Columns.Add("label", "Socket label");
            ports.Columns.Add("status", "Status");
            ports.Columns.Add("device", "Device");
            ports.Columns.Add("speed", "Link speed");
            ports.Columns["device"].FillWeight = 180;
            foreach (DataGridViewColumn column in ports.Columns)
                column.SortMode = DataGridViewColumnSortMode.NotSortable;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            layout.Controls.Add(toolbar, 0, 0);
            layout.Controls.Add(status, 0, 1);
            layout.Controls.Add(ports, 0, 2);
            layout.Controls.Add(audioStatus, 0, 3);
            layout.Controls.Add(new Label
            {
                Text = "Connection events", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft
            }, 0, 4);
            layout.Controls.Add(events, 0, 5);
            Controls.Add(layout);

            darkMode.Checked = DashboardTheme.Load();
            ApplyTheme();
            darkMode.CheckedChanged += (_, _) =>
            {
                ApplyTheme();
                try
                {
                    DashboardTheme.Save(darkMode.Checked);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(this, "The new theme is active for this session. The preference could not be saved.",
                        "Dark mode", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            Shown += async (_, _) => { timer.Start(); await RefreshPorts(); };
            timer.Tick += async (_, _) => await RefreshPorts();
            refresh.Click += async (_, _) => await RefreshPorts();
            saveLog.Click += (_, _) => SaveLog();
            live.CheckedChanged += (_, _) =>
            {
                previous.Clear();
                previousJacks.Clear();
                timer.Enabled = live.Checked;
            };
        }

        private void ApplyTheme()
        {
            DashboardTheme.Apply(this, darkMode.Checked);
            DashboardTheme.ApplyMenu(speedMenu, darkMode.Checked);
        }

        private async Task RefreshPorts()
        {
            if (scanning)
                return;

            scanning = true;
            refresh.Enabled = false;
            try
            {
                var jacks = await Task.Run(ReadSupportedJacks);
                if (IsDisposed)
                    return;
                ShowAudio(jacks);

                var result = await Task.Run(() => (Snapshot: scan(), Labels: PortLabels.Load()));
                if (!IsDisposed)
                    ShowSnapshot(result.Snapshot, result.Labels);
            }
            catch (InvalidOperationException error)
            {
                if (!IsDisposed)
                {
                    previous.Clear();
                    status.Text = error.Message;
                }
            }
            finally
            {
                scanning = false;
                if (!IsDisposed)
                    refresh.Enabled = true;
            }
        }

        private void ShowSnapshot(UsbSnapshot snapshot, PortLabels labels)
        {
            foreach (UsbPort port in snapshot.Ports)
                display.HubNumber(port.HubId);

            var rows = snapshot.Ports.Select(port =>
                ($"Hub {display.HubNumber(port.HubId)} / {port.PortNumber}", labels.Find(port),
                    port.Status, DeviceText(port.DeviceName, port.VendorId, port.ProductId), port.LinkSpeed))
                .Concat(snapshot.ConnectedDevicesFallback.Select(device =>
                    ("Unknown", (string)null, "Connected", DeviceText(device.DeviceName, device.VendorId, device.ProductId), (string)null)))
                .ToArray();
            if (!rows.SequenceEqual(displayedRows))
            {
                ports.Rows.Clear();
                foreach (var row in rows)
                    ports.Rows.Add(row.Item1, row.Item2, row.Item3, row.Item4, row.Item5);
                ports.ClearSelection();
                displayedRows = rows;
            }

            string total = $"{snapshot.Ports.Count(port => port.ConnectionStatusCode == 1)} connected · {snapshot.Ports.Count} ports";
            status.Text = !snapshot.HasPortData
                ? "USB port details unavailable. Devices Windows can identify are shown below."
                : snapshot.Warnings.Count > 0 ? $"{total} · Some port details unavailable" : total;

            if (!live.Checked)
                return;

            var current = PortWatch.ReadablePorts(snapshot);
            foreach (var (key, port) in current)
            {
                if (!previous.TryGetValue(key, out UsbPort before) || !PortWatch.Changed(before, port, includeNames: true))
                    continue;
                string label = labels.Find(port);
                string location = label ?? $"Hub {display.HubNumber(port.HubId)} / {port.PortNumber}";
                DateTimeOffset time = snapshot.CapturedAtUtc.ToLocalTime();
                string description = PortDisplay.DescribeChange(before, port);
                AddEvent(new DashboardEvent(
                    $"{time:HH:mm:ss}   {location}   {description}",
                    PortWatch.FormatHistoryRow(time, before, port, label, description)));
            }
            previous = current;
        }

        private static AudioCheck.Jack[] ReadSupportedJacks()
        {
            try
            {
                return AudioCheck.Scan().Where(jack => jack.SupportsDetection == true).ToArray();
            }
            catch (Exception error) when (error is COMException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        private void ShowAudio(AudioCheck.Jack[] jacks)
        {
            audioStatus.Text = jacks.Length switch
            {
                0 => "3.5 mm audio  ·  Jack detection unavailable",
                1 => jacks[0].Connected ? "3.5 mm audio  ·  Plugged in" : "3.5 mm audio  ·  Unplugged",
                _ => $"3.5 mm audio  ·  {jacks.Count(jack => jack.Connected)} of {jacks.Length} endpoints connected"
            };

            if (!live.Checked)
                return;

            var current = new Dictionary<(string EndpointId, uint Number), bool>();
            DateTimeOffset time = DateTimeOffset.Now;
            foreach (var jack in jacks)
            {
                var key = (jack.EndpointId, jack.Number);
                current[key] = jack.Connected;
                if (!previousJacks.TryGetValue(key, out bool connected) || connected == jack.Connected)
                    continue;

                string action = jack.Connected ? "Plugged in" : "Unplugged";
                string location = $"3.5 mm jack {jack.Number}";
                string timestamp = time.ToString("O", CultureInfo.InvariantCulture);
                AddEvent(new DashboardEvent($"{time:HH:mm:ss}   {location}   {action}",
                    $"{timestamp},,,{location},,,,{action}"));
            }
            previousJacks = current;
        }

        private void AddEvent(DashboardEvent entry)
        {
            if (events.Items.Count == 200)
                events.Items.RemoveAt(events.Items.Count - 1);
            events.Items.Insert(0, entry);
            saveLog.Enabled = true;
        }

        private void SaveLog()
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Save USB event log",
                Filter = "CSV files (*.csv)|*.csv",
                DefaultExt = "csv",
                FileName = "usb-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".csv"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;

            try
            {
                WriteEventLog(dialog.FileName);
                MessageBox.Show(this, $"Saved the log to {dialog.FileName}", "USB event log",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Could not save the log. {error.Message}", "USB event log",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void WriteEventLog(string path)
        {
            var rows = events.Items.Cast<DashboardEvent>().Reverse().Select(entry => entry.CsvRow);
            WriteCsv(path, rows.Prepend(PortWatch.HistoryHeader));
        }

        internal static void WriteCsv(string path, IEnumerable<string> rows)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllLines(temporary, rows, new UTF8Encoding(true));
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private sealed record DashboardEvent(string Text, string CsvRow)
        {
            public override string ToString() => Text;
        }

        private static string DeviceText(string name, string vendorId, string productId) =>
            name ?? (vendorId == null ? "" : $"{vendorId}:{productId}");

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                speedMenu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
