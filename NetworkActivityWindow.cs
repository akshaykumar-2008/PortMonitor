using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace PortMonitor
{
    internal sealed class NetworkActivityWindow : Form
    {
        private readonly Timer timer = new() { Interval = 1000 };
        private readonly TransferUnits units = new();
        private readonly ComboBox adapters = new()
        {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 490, AccessibleName = "Network adapter"
        };
        private readonly Label reading = new()
        {
            Text = "Select your tethering adapter.", AutoSize = true, Margin = new Padding(3, 12, 3, 3)
        };
        private Sample? previous;

        internal readonly record struct Sample(long Timestamp, long Received, long Sent);

        internal NetworkActivityWindow()
        {
            Text = "Network transfer speed";
            ClientSize = new Size(530, 165);
            MinimumSize = Size;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Font;

            var layout = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, Padding = new Padding(16),
                FlowDirection = FlowDirection.TopDown, WrapContents = false
            };
            layout.Controls.AddRange([new Label { Text = "Network adapter", AutoSize = true }, adapters,
                new Label { Text = "Speed unit", AutoSize = true }, units, reading]);
            Controls.Add(layout);

            Load += (_, _) => RefreshAdapters();
            adapters.DropDown += (_, _) => RefreshAdapters();
            adapters.SelectedIndexChanged += (_, _) =>
            {
                previous = null;
                timer.Stop();
                if (adapters.SelectedItem is AdapterChoice)
                {
                    SampleAdapter();
                    timer.Start();
                }
                else
                    reading.Text = "Select your tethering adapter.";
            };
            timer.Tick += (_, _) => SampleAdapter();
        }

        private void RefreshAdapters()
        {
            AdapterChoice[] available;
            try
            {
                available = ConnectedAdapters()
                    .Select(adapter => new AdapterChoice(adapter.Id, $"{adapter.Name} — {adapter.Description}"))
                    .ToArray();
            }
            catch (NetworkInformationException)
            {
                reading.Text = "Windows could not list network adapters.";
                return;
            }

            if (!available.SequenceEqual(adapters.Items.Cast<AdapterChoice>()))
            {
                string selected = (adapters.SelectedItem as AdapterChoice)?.Id;
                adapters.Items.Clear();
                adapters.Items.AddRange(available);
                adapters.SelectedIndex = Array.FindIndex(available, adapter => adapter.Id == selected);
            }
            if (available.Length == 0)
                reading.Text = "No connected network adapters. Turn on USB tethering and reopen the list.";
        }

        private void SampleAdapter()
        {
            if (adapters.SelectedItem is not AdapterChoice choice)
                return;

            try
            {
                var adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(item => item.Id == choice.Id);
                if (adapter?.OperationalStatus != OperationalStatus.Up)
                {
                    previous = null;
                    reading.Text = "Adapter disconnected. Reconnect it or select another adapter.";
                    return;
                }

                var current = ReadCounters(adapter);
                reading.Text = previous is Sample baseline && TryGetRates(baseline, current, out double download, out double upload)
                    ? $"Download  {units.FromMegabits(download):F2} {units.Unit}     Upload  {units.FromMegabits(upload):F2} {units.Unit}"
                    : "Sampling network activity…";
                previous = current;
            }
            catch (NetworkInformationException)
            {
                previous = null;
                reading.Text = "Windows network counters are unavailable for this adapter.";
            }
        }

        internal static NetworkInterface[] ConnectedAdapters() =>
            NetworkInterface.GetAllNetworkInterfaces()
                .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .OrderBy(adapter => adapter.Name).ToArray();

        internal static Sample ReadCounters(NetworkInterface adapter)
        {
            var stats = adapter.GetIPStatistics();
            return new Sample(Stopwatch.GetTimestamp(), stats.BytesReceived, stats.BytesSent);
        }

        internal static bool TryGetRates(Sample before, Sample after, out double download, out double upload)
        {
            download = upload = 0;
            double seconds = Stopwatch.GetElapsedTime(before.Timestamp, after.Timestamp).TotalSeconds;
            if (seconds <= 0 || after.Received < before.Received || after.Sent < before.Sent)
                return false;

            download = (after.Received - before.Received) * 8d / seconds / 1_000_000;
            upload = (after.Sent - before.Sent) * 8d / seconds / 1_000_000;
            return true;
        }

        private sealed record AdapterChoice(string Id, string Label)
        {
            public override string ToString() => Label;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
