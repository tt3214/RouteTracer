using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using RouteTracer.Core;

namespace RouteTracer.Net
{
    /// <summary>
    /// Sends one echo request ("ping") with a chosen time to live. A router that drops it replies
    /// "TTL expired", which reveals the router. Needs no administrator rights and no raw sockets.
    /// </summary>
    public sealed class PingProber : IProber
    {
        private static readonly byte[] Payload = new byte[32];

        public async Task<ProbeResult> ProbeAsync(IPAddress destination, int ttl, int timeoutMs, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var ping = new Ping())
            using (token.Register(() => { try { ping.SendAsyncCancel(); } catch (ObjectDisposedException) { } }))
            {
                PingReply reply;
                try
                {
                    reply = await ping.SendPingAsync(destination, timeoutMs, Payload, new PingOptions(ttl, true)).ConfigureAwait(false);
                }
                catch (Exception) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
                catch (Exception ex) when (ex is PingException || ex is InvalidOperationException || ex is System.Net.Sockets.SocketException)
                {
                    return new ProbeResult { Status = ProbeStatus.Error };
                }
                return Map(reply);
            }
        }

        internal static ProbeResult Map(PingReply reply)
        {
            var address = reply.Address;
            if (address != null && (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))) address = null;
            var ms = (int)Math.Min(int.MaxValue, reply.RoundtripTime);
            switch (reply.Status)
            {
                case IPStatus.Success:
                    return new ProbeResult { Status = ProbeStatus.Success, Address = address, RoundTripMs = ms };
                case IPStatus.TtlExpired:
                case IPStatus.TimeExceeded:
                    return new ProbeResult { Status = ProbeStatus.TtlExpired, Address = address, RoundTripMs = ms };
                case IPStatus.DestinationNetworkUnreachable:
                case IPStatus.DestinationHostUnreachable:
                case IPStatus.DestinationProtocolUnreachable:
                case IPStatus.DestinationPortUnreachable:
                case IPStatus.BadRoute:
                    return address == null
                        ? ProbeResult.Silent
                        : new ProbeResult { Status = ProbeStatus.Unreachable, Address = address, RoundTripMs = ms };
                case IPStatus.TimedOut:
                    return ProbeResult.Silent;
                default:
                    return new ProbeResult { Status = ProbeStatus.Error };
            }
        }
    }
}
