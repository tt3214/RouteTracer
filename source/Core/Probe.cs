using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace RouteTracer.Core
{
    public enum ProbeStatus
    {
        /// <summary>Nothing came back in time.</summary>
        TimedOut = 0,
        /// <summary>The destination itself answered.</summary>
        Success,
        /// <summary>A router on the way answered "time to live expired": a normal hop.</summary>
        TtlExpired,
        /// <summary>A router on the way said the destination cannot be reached.</summary>
        Unreachable,
        /// <summary>The probe could not be sent at all.</summary>
        Error,
    }

    public struct ProbeResult
    {
        public ProbeStatus Status;
        /// <summary>Who answered (a router or the destination). Null when nobody did.</summary>
        public IPAddress Address;
        public int RoundTripMs;

        public static ProbeResult Hop(string address, int ms) => new ProbeResult { Status = ProbeStatus.TtlExpired, Address = IPAddress.Parse(address), RoundTripMs = ms };
        public static ProbeResult Done(string address, int ms) => new ProbeResult { Status = ProbeStatus.Success, Address = IPAddress.Parse(address), RoundTripMs = ms };
        public static ProbeResult Cannot(string address, int ms) => new ProbeResult { Status = ProbeStatus.Unreachable, Address = IPAddress.Parse(address), RoundTripMs = ms };
        public static ProbeResult Silent => new ProbeResult { Status = ProbeStatus.TimedOut };
    }

    /// <summary>Sends one probe with a given time to live. Faked in unit tests and in sample mode.</summary>
    public interface IProber
    {
        Task<ProbeResult> ProbeAsync(IPAddress destination, int ttl, int timeoutMs, CancellationToken token);
    }

    /// <summary>Looks up the host name of a router (reverse DNS). Returns null when there is none.</summary>
    public interface IHopNamer
    {
        Task<string> NameAsync(IPAddress address, CancellationToken token);
    }
}
