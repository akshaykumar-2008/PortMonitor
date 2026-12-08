using System;

namespace PortMonitor
{
    internal sealed class TetheringIncident
    {
        private DateTimeOffset started;
        private double startedAt;
        private string firstSignal;
        private int failedChecks;
        private ProbeResult lastCheck;

        internal string Summary { get; private set; } = "No incident recorded.";

        internal string Observe(DateTimeOffset time, double seconds, uint? usb, bool? adapterUp, ProbeResult? check)
        {
            if (adapterUp != true || usb == 0)
            {
                lastCheck = ProbeResult.Pending;
                failedChecks = 0;
            }
            else if (check is ProbeResult result)
            {
                lastCheck = result;
                failedChecks = result == ProbeResult.Failed ? Math.Min(2, failedChecks + 1) : 0;
            }

            string signal = usb == 0
                ? adapterUp == true ? "USB port reported empty while the selected adapter was still up" : "USB port reported empty"
                : adapterUp == false
                    ? usb == 1 ? "Tethering adapter down with USB still connected" : "Inconclusive: adapter down and USB state unknown"
                    : failedChecks >= 2
                        ? usb == 1 ? "Internet TCP checks failed with USB and adapter up" : "Inconclusive: internet checks failed and USB state unknown"
                        : null;

            if (signal != null)
            {
                bool isNew = firstSignal == null;
                if (isNew)
                {
                    firstSignal = signal;
                    started = time;
                    startedAt = seconds;
                }
                Summary = $"{started:HH:mm:ss} · {firstSignal} · ongoing ({seconds - startedAt:0}s observed)";
                return isNew ? $"Started: {firstSignal}" : "";
            }

            if (firstSignal == null)
                return "";

            if (usb == 1 && adapterUp == true && check == ProbeResult.Reachable)
            {
                Summary = $"{started:HH:mm:ss} · {firstSignal} · recovered after {seconds - startedAt:0}s";
                firstSignal = null;
                return $"Recovered after {seconds - startedAt:0}s";
            }

            Summary = $"{started:HH:mm:ss} · {firstSignal} · awaiting confirmation of recovery";
            return "";
        }

        internal string CheckStatus => lastCheck switch
        {
            ProbeResult.Reachable => "Internet TCP reachable",
            ProbeResult.Failed => failedChecks >= 2 ? "Internet TCP checks failed" : "TCP check failed once",
            ProbeResult.Unavailable => "TCP check unavailable",
            _ => "Awaiting TCP check"
        };
    }
}
