using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace RouteTracer.Core
{
    public enum HopKind { Router, Destination, Silent, Unreachable }

    public enum TraceOutcome
    {
        /// <summary>The destination answered.</summary>
        Reached,
        /// <summary>A router said the destination cannot be reached.</summary>
        Unreachable,
        /// <summary>Several hops in a row stayed silent, so the trace gave up.</summary>
        StoppedSilent,
        /// <summary>The maximum number of hops was used up.</summary>
        MaxHops,
        /// <summary>The user pressed Stop.</summary>
        Cancelled,
    }

    public sealed class TraceOptions
    {
        public int MaxHops { get; set; } = 30;
        public int ProbesPerHop { get; set; } = 3;
        public int TimeoutMs { get; set; } = 1000;
        /// <summary>Give up after this many silent hops in a row (real tracers wait for all 30).</summary>
        public int GiveUpAfterSilentHops { get; set; } = 6;
    }

    /// <summary>One step on the route: up to three probes sent with the same time to live.</summary>
    public sealed class Hop
    {
        public int Number { get; set; }
        public HopKind Kind { get; set; }
        public IPAddress Address { get; set; }
        /// <summary>Reverse DNS name; filled in later, in the background. May stay null.</summary>
        public string HostName { get; set; }
        /// <summary>One entry per probe; null means that probe got no answer.</summary>
        public List<int?> Times { get; set; } = new List<int?>();

        public bool Answered => Kind != HopKind.Silent;
        public int? MinMs { get { var t = Times.Where(x => x.HasValue).Select(x => x.Value).ToList(); return t.Count == 0 ? (int?)null : t.Min(); } }
        public double? AvgMs { get { var t = Times.Where(x => x.HasValue).Select(x => x.Value).ToList(); return t.Count == 0 ? (double?)null : t.Average(); } }
    }

    public sealed class TraceResult
    {
        public string Host { get; set; }
        public IPAddress Destination { get; set; }
        public TraceOutcome Outcome { get; set; }
        public List<Hop> Hops { get; } = new List<Hop>();
    }

    public static class TraceRunner
    {
        /// <summary>
        /// Walks the route one hop at a time. <paramref name="onHop"/> is called as soon as each hop is known.
        /// Never throws for cancellation: the partial result comes back with outcome Cancelled.
        /// </summary>
        public static async Task<TraceResult> RunAsync(IProber prober, string host, IPAddress destination, TraceOptions options,
            Action<Hop> onHop, CancellationToken token)
        {
            options = options ?? new TraceOptions();
            var result = new TraceResult { Host = host, Destination = destination, Outcome = TraceOutcome.MaxHops };
            var silentRun = 0;

            for (var ttl = 1; ttl <= options.MaxHops; ttl++)
            {
                if (token.IsCancellationRequested) { result.Outcome = TraceOutcome.Cancelled; return result; }

                ProbeResult[] replies;
                try
                {
                    var probes = Enumerable.Range(0, options.ProbesPerHop)
                        .Select(_ => prober.ProbeAsync(destination, ttl, options.TimeoutMs, token)).ToArray();
                    replies = await Task.WhenAll(probes);
                }
                catch (OperationCanceledException)
                {
                    result.Outcome = TraceOutcome.Cancelled;
                    return result;
                }
                if (token.IsCancellationRequested) { result.Outcome = TraceOutcome.Cancelled; return result; }

                var hop = Build(ttl, replies);
                result.Hops.Add(hop);
                onHop?.Invoke(hop);

                if (hop.Kind == HopKind.Destination) { result.Outcome = TraceOutcome.Reached; return result; }
                if (hop.Kind == HopKind.Unreachable) { result.Outcome = TraceOutcome.Unreachable; return result; }

                silentRun = hop.Kind == HopKind.Silent ? silentRun + 1 : 0;
                if (silentRun >= options.GiveUpAfterSilentHops) { result.Outcome = TraceOutcome.StoppedSilent; return result; }
            }
            return result;
        }

        internal static Hop Build(int number, ProbeResult[] replies)
        {
            var hop = new Hop { Number = number };
            foreach (var r in replies)
            {
                var answered = r.Status == ProbeStatus.Success || r.Status == ProbeStatus.TtlExpired || r.Status == ProbeStatus.Unreachable;
                hop.Times.Add(answered ? Math.Max(0, r.RoundTripMs) : (int?)null);
            }

            var success = replies.FirstOrDefault(r => r.Status == ProbeStatus.Success && r.Address != null);
            var router = replies.FirstOrDefault(r => r.Status == ProbeStatus.TtlExpired && r.Address != null);
            var cannot = replies.FirstOrDefault(r => r.Status == ProbeStatus.Unreachable && r.Address != null);
            if (success.Address != null) { hop.Kind = HopKind.Destination; hop.Address = success.Address; }
            else if (router.Address != null) { hop.Kind = HopKind.Router; hop.Address = router.Address; }
            else if (cannot.Address != null) { hop.Kind = HopKind.Unreachable; hop.Address = cannot.Address; }
            else
            {
                hop.Kind = HopKind.Silent;
                for (var i = 0; i < hop.Times.Count; i++) hop.Times[i] = null;
            }
            return hop;
        }
    }
}
