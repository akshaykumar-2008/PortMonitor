using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace PortMonitor
{
    internal enum ProbeResult { Pending, Unavailable, Reachable, Failed }

    internal static class TetheringProbe
    {
        private static readonly IPAddress[] Targets = [IPAddress.Parse("1.1.1.1"), IPAddress.Parse("8.8.8.8")];

        internal static async Task<ProbeResult> CheckAsync(NetworkInterface adapter)
        {
            try
            {
                var properties = adapter.GetIPProperties();
                int index = properties.GetIPv4Properties()?.Index ?? 0;
                var address = properties.UnicastAddresses.FirstOrDefault(item =>
                    item.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(item.Address) && item.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)?.Address;
                if (index <= 0 || address == null)
                    return ProbeResult.Unavailable;

                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(900));
                var results = await Task.WhenAll(Targets.Select(target => ConnectAsync(index, address, target, timeout.Token)));
                return results.Contains(ProbeResult.Reachable) ? ProbeResult.Reachable :
                    results.All(result => result == ProbeResult.Failed) ? ProbeResult.Failed : ProbeResult.Unavailable;
            }
            catch (NetworkInformationException)
            {
                return ProbeResult.Unavailable;
            }
        }

        private static async Task<ProbeResult> ConnectAsync(int index, IPAddress address, IPAddress target, CancellationToken stop)
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                // Winsock IP_UNICAST_IF takes the outgoing IPv4 interface index in network byte order.
                const SocketOptionName unicastInterface = (SocketOptionName)31;
                socket.SetSocketOption(SocketOptionLevel.IP, unicastInterface, IPAddress.HostToNetworkOrder(index));
                socket.Bind(new IPEndPoint(address, 0));
            }
            catch (SocketException)
            {
                // Without a verified binding, do not try the default route.
                return ProbeResult.Unavailable;
            }

            try
            {
                await socket.ConnectAsync(new IPEndPoint(target, 443), stop);
                return ProbeResult.Reachable;
            }
            catch (SocketException error) when (error.SocketErrorCode is SocketError.AddressNotAvailable or SocketError.AccessDenied)
            {
                return ProbeResult.Unavailable;
            }
            catch (Exception error) when (error is SocketException or OperationCanceledException)
            {
                return ProbeResult.Failed;
            }
        }
    }
}
