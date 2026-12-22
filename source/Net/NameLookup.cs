using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using RouteTracer.Core;

namespace RouteTracer.Net
{
    /// <summary>Reverse DNS for routers, with a short time limit so a slow DNS server never holds anything up.</summary>
    public sealed class DnsHopNamer : IHopNamer
    {
        private readonly int _timeoutMs;
        public DnsHopNamer(int timeoutMs = 2000) { _timeoutMs = timeoutMs; }

        public async Task<string> NameAsync(IPAddress address, CancellationToken token)
        {
            try
            {
                var lookup = Dns.GetHostEntryAsync(address);
                var done = await Task.WhenAny(lookup, Task.Delay(_timeoutMs, token)).ConfigureAwait(false);
                if (done != lookup || lookup.Status != TaskStatus.RanToCompletion) { Swallow(lookup); return null; }
                var name = lookup.Result.HostName;
                // When there is no name, Windows hands back the address itself.
                return string.IsNullOrWhiteSpace(name) || name == address.ToString() ? null : name;
            }
            catch (Exception ex) when (ex is SocketException || ex is OperationCanceledException || ex is ArgumentException)
            {
                return null;
            }
        }

        private static void Swallow(Task t) => t.ContinueWith(x => { var _ = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
    }

    public static class DestinationResolver
    {
        /// <summary>Finds the address to trace. Prefers IPv4. Returns null when the name does not exist.</summary>
        public static async Task<IPAddress> ResolveAsync(string host, CancellationToken token)
        {
            if (IPAddress.TryParse(host, out var literal)) return literal;
            try
            {
                var lookup = Dns.GetHostAddressesAsync(host);
                var done = await Task.WhenAny(lookup, Task.Delay(8000, token)).ConfigureAwait(false);
                if (done != lookup) { _ = lookup.ContinueWith(x => { var _ = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted); token.ThrowIfCancellationRequested(); return null; }
                var all = lookup.Result;
                return all.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? all.FirstOrDefault();
            }
            catch (SocketException) { return null; }
            catch (ArgumentException) { return null; }
        }
    }
}
