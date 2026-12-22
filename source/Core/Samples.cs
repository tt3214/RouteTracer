using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace RouteTracer.Core
{
    /// <summary>A prober that answers from a script: (ttl, probe index) -> result. Used by tests and sample mode.</summary>
    public sealed class ScriptedProber : IProber
    {
        private readonly Func<int, int, ProbeResult> _script;
        private readonly int _delayMs;
        private readonly Dictionary<int, int> _counts = new Dictionary<int, int>();
        public int ProbesSent { get; private set; }

        public ScriptedProber(Func<int, int, ProbeResult> script, int delayMs = 0)
        {
            _script = script;
            _delayMs = delayMs;
        }

        public async Task<ProbeResult> ProbeAsync(IPAddress destination, int ttl, int timeoutMs, CancellationToken token)
        {
            int index;
            lock (_counts)
            {
                ProbesSent++;
                _counts.TryGetValue(ttl, out index);
                _counts[ttl] = index + 1;
            }
            if (_delayMs > 0) await Task.Delay(_delayMs, token);
            token.ThrowIfCancellationRequested();
            return _script(ttl, index);
        }
    }

    public sealed class ScriptedNamer : IHopNamer
    {
        private readonly Dictionary<string, string> _names;
        private readonly int _delayMs;
        public ScriptedNamer(Dictionary<string, string> names, int delayMs = 0) { _names = names; _delayMs = delayMs; }

        public async Task<string> NameAsync(IPAddress address, CancellationToken token)
        {
            if (_delayMs > 0) await Task.Delay(_delayMs, token);
            return _names.TryGetValue(address.ToString(), out var n) ? n : null;
        }
    }

    /// <summary>
    /// A made-up trace using documentation-only addresses (192.168.1.1, 203.0.113.x, 198.51.100.x, 192.0.2.x).
    /// The app uses it ONLY when the environment variable WUH_SAMPLE is set, so website screenshots never
    /// show a real network. WUH_SAMPLE=1 reaches the destination; WUH_SAMPLE=stalled stops part-way.
    /// </summary>
    public static class Samples
    {
        public sealed class Sample
        {
            public string Host;
            public IPAddress Destination;
            public IProber Prober;
            public IHopNamer Namer;
        }

        private static readonly string[] Path =
        {
            "192.168.1.1", "203.0.113.1", "203.0.113.17", null, null, "198.51.100.9",
            "198.51.100.22", "198.51.100.130", "198.51.100.141", "192.0.2.12", "192.0.2.80",
        };

        private static readonly int[] BaseMs = { 1, 8, 10, 0, 0, 14, 17, 52, 54, 55, 57 };

        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "192.168.1.1", "router.example.net" },
            { "203.0.113.1", "edge1.isp.example.net" },
            { "203.0.113.17", "core2.isp.example.net" },
            { "198.51.100.9", "peer.transit.example.net" },
            { "198.51.100.22", "ae1.transit.example.net" },
            { "198.51.100.130", "xe-3.transit.example.net" },
            { "198.51.100.141", "gw.cdn.example.net" },
            { "192.0.2.12", "lb1.cdn.example.net" },
            { "192.0.2.80", "www.example.com" },
        };

        public static Sample Get(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var stalled = string.Equals(name, "stalled", StringComparison.OrdinalIgnoreCase);
            var last = stalled ? 6 : Path.Length; // stalled: nothing answers after hop 6
            var prober = new ScriptedProber((ttl, probe) =>
            {
                if (ttl > last) return ProbeResult.Silent;
                var ip = Path[ttl - 1];
                if (ip == null) return ProbeResult.Silent;
                var ms = BaseMs[ttl - 1] + (probe == 1 ? 1 : probe == 2 ? 0 : 2) * (ttl > 2 ? 1 : 0);
                return ttl == Path.Length ? ProbeResult.Done(ip, ms) : ProbeResult.Hop(ip, ms);
            }, delayMs: 70);
            return new Sample
            {
                Host = "www.example.com",
                Destination = IPAddress.Parse("192.0.2.80"),
                Prober = prober,
                Namer = new ScriptedNamer(Names, delayMs: 250),
            };
        }
    }
}
