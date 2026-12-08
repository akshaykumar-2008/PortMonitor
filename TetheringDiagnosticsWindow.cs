using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PortMonitor
{
    internal sealed class TetheringDiagnosticsWindow : Form
    {
        private const int ChartSeconds = 180;
        private const int ProbeIntervalSeconds = 4;
        private readonly Func<UsbSnapshot> scan;
        private readonly Timer timer = new() { Interval = 1000 };
        private readonly TransferUnits units = new();
        private readonly ComboBox ports = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, AccessibleName = "USB port" };
        private readonly ComboBox adapters = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 430, AccessibleName = "Tethering adapter" };
        private readonly Button refresh = new() { Text = "Refresh choices", AutoSize = true };
        private readonly Button start = new() { Text = "Start", AutoSize = true, Enabled = false };
        private readonly Button export = new() { Text = "Export CSV…", AutoSize = true, Enabled = false };
        private readonly Label status = new() { Text = "Select the phone's USB port and tethering adapter.", AutoSize = true };
        private readonly Label incidentStatus = new()
        {
            Text = "Start checks two public IPv4 endpoints through the selected adapter.", Dock = DockStyle.Fill, AutoEllipsis = true
        };
        private readonly Panel graph = new() { Dock = DockStyle.Fill, AccessibleName = "Download and upload chart" };
        private readonly List<Reading> readings = new();
        private readonly Stopwatch elapsed = new();
        private NetworkActivityWindow.Sample? previousCounters;
        private TetheringIncident incident = new();
        private double nextProbe;
        private bool? previousConnection;
        private bool sampling;
        private int session;
        private int chartStart;
        private PortChoice selectedPort;
        private AdapterChoice selectedAdapter;

        internal TetheringDiagnosticsWindow(Func<UsbSnapshot> scan)
        {
            this.scan = scan ?? throw new ArgumentNullException(nameof(scan));
            Text = "Tethering diagnostics";
            ClientSize = new Size(800, 420);
            MinimumSize = new Size(590, 310);
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
            actions.Controls.AddRange([ports, adapters, refresh, start, export, units]);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 5 };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(actions, 0, 0);
            layout.Controls.Add(status, 0, 1);
            layout.Controls.Add(incidentStatus, 0, 2);
            layout.Controls.Add(graph, 0, 3);
            layout.Controls.Add(new Label
            {
                Text = "Download (blue)   Upload (purple)   USB connected (green)   USB disconnected (red)",
                AutoSize = true
            }, 0, 4);
            Controls.Add(layout);

            Shown += async (_, _) => await RefreshChoices();
            refresh.Click += async (_, _) => await RefreshChoices();
            ports.SelectedIndexChanged += (_, _) => EnableStart();
            adapters.SelectedIndexChanged += (_, _) => EnableStart();
            start.Click += async (_, _) =>
            {
                if (timer.Enabled)
                {
                    timer.Stop();
                    session++;
                    ports.Enabled = adapters.Enabled = refresh.Enabled = true;
                    start.Text = "Start";
                    status.Text = "Session stopped. Export CSV to keep the readings.";
                    return;
                }

                selectedPort = (PortChoice)ports.SelectedItem;
                selectedAdapter = (AdapterChoice)adapters.SelectedItem;
                readings.Clear();
                chartStart = 0;
                previousCounters = null;
                previousConnection = null;
                incident = new TetheringIncident();
                incidentStatus.Text = incident.Summary;
                nextProbe = 0;
                export.Enabled = false;
                ports.Enabled = adapters.Enabled = refresh.Enabled = false;
                start.Text = "Stop";
                status.Text = "Collecting the first sample…";
                graph.Invalidate();
                elapsed.Restart();
                timer.Start();
                await TakeSample();
            };
            timer.Tick += async (_, _) => await TakeSample();
            graph.Paint += DrawChart;
            units.SelectedIndexChanged += (_, _) =>
            {
                if (timer.Enabled && readings.Count > 0)
                    ShowReading(readings[^1]);
                graph.Invalidate();
            };
            export.Click += (_, _) => Export();
        }

        private void EnableStart() => start.Enabled = ports.SelectedItem != null && adapters.SelectedItem != null;

        private async Task RefreshChoices()
        {
            refresh.Enabled = ports.Enabled = adapters.Enabled = start.Enabled = false;
            try
            {
                var choices = await Task.Run(() =>
                {
                    var labels = PortLabels.Load();
                    var display = new PortDisplay();
                    var portChoices = PortWatch.ReadablePorts(scan()).Values.Select(port =>
                        new PortChoice(port.HubId, port.PortNumber,
                            labels.Find(port) ?? $"Hub {display.HubNumber(port.HubId)} / {port.PortNumber}", port.DeviceName)).ToArray();
                    var adapterChoices = NetworkActivityWindow.ConnectedAdapters()
                        .Select(adapter => new AdapterChoice(adapter.Id, $"{adapter.Name} - {adapter.Description}")).ToArray();
                    return (Ports: portChoices, Adapters: adapterChoices);
                });
                if (IsDisposed)
                    return;
                var existingPort = ports.SelectedItem as PortChoice;
                var existingAdapter = adapters.SelectedItem as AdapterChoice;
                ports.Items.Clear();
                ports.Items.AddRange(choices.Ports);
                adapters.Items.Clear();
                adapters.Items.AddRange(choices.Adapters);
                ports.SelectedIndex = Array.FindIndex(choices.Ports,
                    port => port.HubId == existingPort?.HubId && port.Number == existingPort?.Number);
                adapters.SelectedIndex = Array.FindIndex(choices.Adapters, adapter => adapter.Id == existingAdapter?.Id);
                status.Text = choices.Ports.Length == 0 ? "USB port details are unavailable." :
                    choices.Adapters.Length == 0 ? "Turn on USB tethering, then refresh choices." :
                    "Select the phone's USB port and tethering adapter.";
            }
            catch (Exception error) when (error is InvalidOperationException or NetworkInformationException)
            {
                if (!IsDisposed)
                    status.Text = $"Could not read device choices. {error.Message}";
            }
            finally
            {
                if (!IsDisposed)
                {
                    refresh.Enabled = ports.Enabled = adapters.Enabled = true;
                    EnableStart();
                }
            }
        }

        private async Task TakeSample()
        {
            if (sampling || !timer.Enabled)
                return;
            sampling = true;
            int version = session;
            var port = selectedPort;
            var adapter = selectedAdapter;
            bool probeDue = elapsed.Elapsed.TotalSeconds >= nextProbe;
            try
            {
                var sample = await Task.Run(async () =>
                {
                    uint? state = null;
                    bool? adapterUp = null;
                    NetworkActivityWindow.Sample? counters = null;
                    ProbeResult? probe = null;
                    try
                    {
                        state = scan().Ports.FirstOrDefault(item =>
                            item.HubId == port.HubId && item.PortNumber == port.Number)?.ConnectionStatusCode;
                    }
                    catch (InvalidOperationException)
                    {
                        // Record the USB reading as unavailable while continuing to sample the adapter.
                    }
                    try
                    {
                        var device = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(item => item.Id == adapter.Id);
                        adapterUp = device?.OperationalStatus == OperationalStatus.Up;
                        if (adapterUp == true)
                        {
                            if (probeDue && state != 0)
                                probe = await TetheringProbe.CheckAsync(device);
                            counters = NetworkActivityWindow.ReadCounters(device);
                        }
                    }
                    catch (NetworkInformationException)
                    {
                        // Leave a gap in the speed series when Windows cannot read the adapter.
                    }
                    return (Time: DateTimeOffset.Now, Seconds: elapsed.Elapsed.TotalSeconds, State: state,
                        Counters: counters, AdapterUp: adapterUp, Probe: probe);
                });
                if (!IsDisposed && version == session)
                {
                    if (sample.AdapterUp != true || sample.State == 0)
                        nextProbe = 0;
                    else if (sample.Probe.HasValue)
                        nextProbe = sample.Seconds + ProbeIntervalSeconds;
                    Record(sample.Time, sample.Seconds, sample.State, sample.Counters, sample.AdapterUp, sample.Probe);
                }
            }
            finally
            {
                sampling = false;
            }
        }

        private void Record(DateTimeOffset time, double seconds, uint? state, NetworkActivityWindow.Sample? counters,
            bool? adapterUp, ProbeResult? probe)
        {
            string usb = state switch { 0 => "Disconnected", 1 => "Connected", null => "Unavailable", _ => "Changing" };
            string change = "";
            if (state is 0 or 1)
            {
                bool connected = state == 1;
                if (previousConnection.HasValue && previousConnection.Value != connected)
                    change = usb;
                previousConnection = connected;
            }
            else if (state == null)
                previousConnection = null;

            double? download = null;
            double? upload = null;
            if (previousCounters is { } before && counters is { } after &&
                NetworkActivityWindow.TryGetRates(before, after, out double down, out double up))
                (download, upload) = (down, up);
            previousCounters = counters;

            string incidentEvent = incident.Observe(time, seconds, state, adapterUp, probe);
            incidentStatus.Text = incident.Summary;
            string adapterState = adapterUp switch { true => "Up", false => "Down", null => "Unavailable" };
            readings.Add(new Reading(time, seconds, usb, change, download, upload, adapterState, probe, incidentEvent));
            while (readings[chartStart].Seconds < seconds - ChartSeconds)
                chartStart++;
            export.Enabled = true;
            ShowReading(readings[^1]);
            graph.Invalidate();
        }

        private void ShowReading(Reading reading)
        {
            string traffic = reading.Download is double down && reading.Upload is double up
                ? $"Download {units.FromMegabits(down):F2} {units.Unit}   Upload {units.FromMegabits(up):F2} {units.Unit}"
                : previousCounters.HasValue ? "Sampling adapter…" : "Adapter reading unavailable";
            status.Text = $"USB {reading.Usb.ToLowerInvariant()}   |   Adapter {reading.AdapterState.ToLowerInvariant()}   |   {incident.CheckStatus}\n{traffic}";
        }

        private void DrawChart(object sender, PaintEventArgs args)
        {
            if (readings.Count == 0 || graph.Width < 90 || graph.Height < 60)
                return;

            var plot = new Rectangle(54, 10, graph.Width - 64, graph.Height - 34);
            var visible = readings.GetRange(chartStart, readings.Count - chartStart);
            double end = Math.Max(ChartSeconds, visible[^1].Seconds);
            double max = Math.Max(1, visible.Max(row => Math.Max(row.Download ?? 0, row.Upload ?? 0)));
            float X(Reading row) => plot.Left + (float)((row.Seconds - (end - ChartSeconds)) / ChartSeconds * plot.Width);
            float Y(double rate) => plot.Bottom - (float)(rate / max * plot.Height);
            using var axis = new Pen(graph.ForeColor);
            using var text = new SolidBrush(graph.ForeColor);
            using var down = new Pen(Color.DodgerBlue, 2);
            using var up = new Pen(Color.MediumOrchid, 2);
            using var connected = new Pen(Color.SeaGreen, 2);
            using var disconnected = new Pen(Color.IndianRed, 2);
            args.Graphics.DrawRectangle(axis, plot);
            args.Graphics.DrawString($"{units.FromMegabits(max):0.##} {units.Unit}", Font, text, 1, 2);
            args.Graphics.DrawString("0", Font, text, 34, plot.Bottom - Font.Height);
            args.Graphics.DrawString($"{end - ChartSeconds:0} s", Font, text, plot.Left, plot.Bottom + 3);
            string endLabel = $"{end:0} s";
            args.Graphics.DrawString(endLabel, Font, text, plot.Right - args.Graphics.MeasureString(endLabel, Font).Width, plot.Bottom + 3);
            Reading previous = null;
            foreach (Reading row in visible)
            {
                float x = X(row);
                if (row.Change.Length > 0)
                    args.Graphics.DrawLine(row.Change == "Connected" ? connected : disconnected, x, plot.Top, x, plot.Bottom);
                if (previous?.Download is double priorDown && row.Download is double currentDown)
                    args.Graphics.DrawLine(down, X(previous), Y(priorDown), x, Y(currentDown));
                if (previous?.Upload is double priorUp && row.Upload is double currentUp)
                    args.Graphics.DrawLine(up, X(previous), Y(priorUp), x, Y(currentUp));
                previous = row;
            }
        }

        private void Export()
        {
            using var dialog = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv", DefaultExt = "csv",
                FileName = $"tethering-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                WriteSession(dialog.FileName);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Could not export the session. {error.Message}", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void WriteSession(string path)
        {
            string port = PortWatch.CsvText(selectedPort.Label);
            string adapter = PortWatch.CsvText(selectedAdapter.Label);
            double? ConvertRate(double? rate) => rate is double value ? units.FromMegabits(value) : null;
            var rows = readings.Select(row => FormattableString.Invariant(
                $"{row.Time:O},{row.Seconds:F3},{selectedPort.HubId},{selectedPort.Number},{port},{adapter},{row.Usb},{row.Change},{ConvertRate(row.Download):F3},{ConvertRate(row.Upload):F3},{row.AdapterState},{row.Probe},{PortWatch.CsvText(row.IncidentEvent)}"));
            PortDashboard.WriteCsv(path, rows.Prepend(
                $"Timestamp,Elapsed seconds,Hub ID,Port,Socket,Adapter,USB state,USB event,Download {units.Unit},Upload {units.Unit},Adapter state,TCP check,Incident event"));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                timer.Dispose();
            base.Dispose(disposing);
        }

        private sealed record Reading(DateTimeOffset Time, double Seconds, string Usb, string Change, double? Download, double? Upload,
            string AdapterState, ProbeResult? Probe, string IncidentEvent);
        private sealed record PortChoice(string HubId, int Number, string Label, string Device)
        {
            public override string ToString() => Device == null ? Label : $"{Label} - {Device}";
        }
        private sealed record AdapterChoice(string Id, string Label)
        {
            public override string ToString() => Label;
        }
    }
}
