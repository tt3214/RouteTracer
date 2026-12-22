using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using RouteTracer.Core;
using RouteTracer.Net;

namespace RouteTracer.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();
        private static readonly IPAddress Dest = IPAddress.Parse("192.0.2.80");

        private static TraceResult Trace(Func<int, int, ProbeResult> script, TraceOptions o = null, CancellationToken? ct = null) =>
            TraceRunner.RunAsync(new ScriptedProber(script), "www.example.com", Dest, o, null, ct ?? CancellationToken.None).GetAwaiter().GetResult();

        // Hop n answers with address 198.51.100.n and n*10 ms (+0, +1, +2 per probe); destination at hop `reach`.
        private static Func<int, int, ProbeResult> Path(int reach, params int[] silent) => (ttl, p) =>
        {
            if (silent.Contains(ttl) || ttl > reach) return ProbeResult.Silent;
            return ttl == reach ? ProbeResult.Done("192.0.2.80", ttl * 10 + p) : ProbeResult.Hop("198.51.100." + ttl, ttl * 10 + p);
        };

        private static int Main(string[] args)
        {
            // ---- input ----
            string H(string raw) { var r = HostInput.Normalise(raw); return r.IsValid ? r.Host : null; }
            Run("Plain host name is kept", () => Assert(H("www.example.com") == "www.example.com"));
            Run("Surrounding spaces and capitals are removed", () => Assert(H("  WWW.Example.COM  ") == "www.example.com"));
            Run("https URL is reduced to the host", () => Assert(H("https://www.example.com/path/page?x=1#top") == "www.example.com"));
            Run("http URL with port and user info", () => Assert(H("http://user:pw@example.org:8080/a") == "example.org"));
            Run("Trailing dot removed", () => Assert(H("example.com.") == "example.com"));
            Run("Backslash path removed", () => Assert(H("example.com\\x") == "example.com"));
            Run("IPv4 address accepted", () => Assert(H("192.0.2.1") == "192.0.2.1"));
            Run("IPv4 with port", () => Assert(H("192.0.2.1:443") == "192.0.2.1"));
            Run("IPv6 in brackets with port", () => Assert(H("[2001:db8::1]:443") == "2001:db8::1"));
            Run("Plain IPv6 accepted", () => Assert(H("2001:db8::1") == "2001:db8::1"));
            Run("Single label name accepted (localhost, router)", () => Assert(H("localhost") == "localhost" && H("router") == "router"));
            Run("Internationalised name becomes ASCII", () => Assert(H("bücher.example") == "xn--bcher-kva.example"));
            Run("Empty input rejected", () => Assert(H("") == null && H("   ") == null && H(null) == null && H("https://") == null));
            Run("Spaces inside rejected", () => Assert(H("exa mple.com") == null));
            Run("Bad IPv4 rejected", () => Assert(H("999.1.1.1") == null && H("1.2.3") == null && H("1234") == null && H("1.2.3.4.5") == null));
            Run("Bad characters rejected", () => Assert(H("exa$mple.com") == null && H("-bad.com") == null && H("bad-.com") == null && H("a..b") == null));
            Run("Too long label rejected", () => Assert(H(new string('a', 64) + ".com") == null));
            Run("Bad IPv6 rejected", () => Assert(H("2001:zz::1") == null && H("[2001:db8::1") == null));
            Run("Error messages are friendly (no exception text)", () => Assert(HostInput.Normalise("a b").Error.Contains("spaces")));

            // ---- runner ----
            Run("Destination reached: stops at that hop", () =>
            {
                var t = Trace(Path(5));
                Assert(t.Outcome == TraceOutcome.Reached && t.Hops.Count == 5);
                Assert(t.Hops.Last().Kind == HopKind.Destination && t.Hops.Take(4).All(h => h.Kind == HopKind.Router));
            });
            Run("Destination reached early (hop 1): one hop", () =>
            {
                var t = Trace(Path(1));
                Assert(t.Outcome == TraceOutcome.Reached && t.Hops.Count == 1);
            });
            Run("Three probes per hop with their own times", () =>
            {
                var h = Trace(Path(3)).Hops[1];
                Assert(h.Times.Count == 3 && h.Times.SequenceEqual(new int?[] { 20, 21, 22 }));
                Assert(h.MinMs == 20 && Math.Abs(h.AvgMs.Value - 21) < 0.001);
            });
            Run("Hop callback fires once per hop, in order", () =>
            {
                var seen = new List<int>();
                TraceRunner.RunAsync(new ScriptedProber(Path(4)), "x", Dest, null, h => seen.Add(h.Number), CancellationToken.None).GetAwaiter().GetResult();
                Assert(seen.SequenceEqual(new[] { 1, 2, 3, 4 }));
            });
            Run("Silent middle hop does not stop the trace", () =>
            {
                var t = Trace(Path(6, 3));
                Assert(t.Outcome == TraceOutcome.Reached && t.Hops.Count == 6 && t.Hops[2].Kind == HopKind.Silent);
                Assert(t.Hops[2].Address == null && t.Hops[2].Times.All(x => !x.HasValue));
            });
            Run("One probe of three lost: hop still answered, time is *", () =>
            {
                var t = Trace((ttl, p) => ttl == 1 && p == 1 ? ProbeResult.Silent : Path(2)(ttl, p));
                Assert(t.Hops[0].Kind == HopKind.Router && t.Hops[0].Times[1] == null && t.Hops[0].Times[0].HasValue);
                Assert(t.Hops[0].AvgMs.HasValue);
            });
            Run("All-silent tail: gives up after 6 silent hops", () =>
            {
                var t = Trace(Path(99).Compose(ttl => ttl > 4));
                Assert(t.Outcome == TraceOutcome.StoppedSilent && t.Hops.Count == 10, "hops=" + t.Hops.Count);
            });
            Run("Nothing ever answers: stops after 6 hops, no answered hop", () =>
            {
                var t = Trace((ttl, p) => ProbeResult.Silent);
                Assert(t.Outcome == TraceOutcome.StoppedSilent && t.Hops.Count == 6 && t.Hops.All(h => !h.Answered));
            });
            Run("Silent run shorter than the limit is reset by an answer", () =>
            {
                var t = Trace(Path(14, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13));
                Assert(t.Outcome == TraceOutcome.Reached && t.Hops.Count == 14);
            });
            Run("Custom silent limit respected", () =>
            {
                var t = Trace((ttl, p) => ProbeResult.Silent, new TraceOptions { GiveUpAfterSilentHops = 2 });
                Assert(t.Hops.Count == 2 && t.Outcome == TraceOutcome.StoppedSilent);
            });
            Run("Max hops reached (destination never answers but routers do)", () =>
            {
                var t = Trace((ttl, p) => ProbeResult.Hop("198.51.100." + ttl, ttl));
                Assert(t.Outcome == TraceOutcome.MaxHops && t.Hops.Count == 30);
            });
            Run("Max hops option respected", () =>
            {
                var t = Trace((ttl, p) => ProbeResult.Hop("198.51.100." + ttl, ttl), new TraceOptions { MaxHops = 5 });
                Assert(t.Outcome == TraceOutcome.MaxHops && t.Hops.Count == 5);
            });
            Run("Router says unreachable: trace ends there", () =>
            {
                var t = Trace((ttl, p) => ttl < 4 ? ProbeResult.Hop("198.51.100." + ttl, ttl) : ProbeResult.Cannot("198.51.100.4", 5));
                Assert(t.Outcome == TraceOutcome.Unreachable && t.Hops.Count == 4 && t.Hops.Last().Kind == HopKind.Unreachable);
            });
            Run("Probe errors count as no answer", () =>
            {
                var t = Trace((ttl, p) => new ProbeResult { Status = ProbeStatus.Error });
                Assert(t.Hops.All(h => h.Kind == HopKind.Silent));
            });
            Run("Zero millisecond replies are kept as 0", () =>
            {
                var t = Trace((ttl, p) => ProbeResult.Done("192.0.2.80", 0));
                Assert(t.Hops[0].MinMs == 0 && t.Hops[0].Times.All(x => x == 0));
            });
            Run("Cancel before start: Cancelled, no hops, no probes", () =>
            {
                var cts = new CancellationTokenSource(); cts.Cancel();
                var prober = new ScriptedProber(Path(5));
                var t = TraceRunner.RunAsync(prober, "x", Dest, null, null, cts.Token).GetAwaiter().GetResult();
                Assert(t.Outcome == TraceOutcome.Cancelled && t.Hops.Count == 0 && prober.ProbesSent == 0);
            });
            Run("Cancel mid-trace: partial result, Cancelled", () =>
            {
                var cts = new CancellationTokenSource();
                var prober = new ScriptedProber(Path(20), delayMs: 5);
                var t = TraceRunner.RunAsync(prober, "x", Dest, null, h => { if (h.Number == 3) cts.Cancel(); }, cts.Token).GetAwaiter().GetResult();
                Assert(t.Outcome == TraceOutcome.Cancelled && t.Hops.Count == 3, "hops=" + t.Hops.Count);
            });

            // ---- summary ----
            Run("Summary: reached, plural and time", () =>
            {
                var s = TraceSummary.Summarise(Trace(Path(5)));
                Assert(s.Level == SummaryLevel.Good && s.Headline == "Reached www.example.com in 5 hops, 51 ms", s.Headline);
            });
            Run("Summary: reached in 1 hop is singular, under 1 ms", () =>
            {
                var s = TraceSummary.Summarise(Trace((t, p) => ProbeResult.Done("192.0.2.80", 0)));
                Assert(s.Headline == "Reached www.example.com in 1 hop, under 1 ms", s.Headline);
            });
            Run("Summary: silent tail names the last answering hop", () =>
            {
                var s = TraceSummary.Summarise(Trace(Path(99).Compose(ttl => ttl > 6)));
                Assert(s.Level == SummaryLevel.Notice);
                Assert(s.Headline == "The route stops after hop 6: a router or firewall is not answering.", s.Headline);
                Assert(s.Notes.Any(n => n.Contains("may still be online")));
            });
            Run("Summary: nothing answers at all", () =>
            {
                var s = TraceSummary.Summarise(Trace((t, p) => ProbeResult.Silent));
                Assert(s.Level == SummaryLevel.Problem && s.Headline.StartsWith("Nothing answered"));
            });
            Run("Summary: one silent middle hop wording", () =>
            {
                var s = TraceSummary.Summarise(Trace(Path(6, 4)));
                Assert(s.Notes[0] == "Hop 4 does not answer, which is normal for some routers.", s.Notes[0]);
            });
            Run("Summary: silent range wording uses an en dash", () =>
            {
                var s = TraceSummary.Summarise(Trace(Path(8, 4, 5)));
                Assert(s.Notes[0] == "Hops 4\u20135 do not answer, which is normal for some routers.", s.Notes[0]);
            });
            Run("Summary: separate silent ranges are joined", () =>
            {
                var s = TraceSummary.Summarise(Trace(Path(9, 2, 3, 6)));
                Assert(s.Notes[0] == "Hops 2\u20133 and 6 do not answer, which is normal for some routers.", s.Notes[0]);
            });
            Run("Summary: a silent tail is not described as a normal gap", () =>
            {
                var s = TraceSummary.Summarise(Trace(Path(99).Compose(ttl => ttl > 3)));
                Assert(!s.Notes.Any(n => n.Contains("normal for some routers")));
            });
            Run("Summary: unreachable", () =>
            {
                var s = TraceSummary.Summarise(Trace((ttl, p) => ttl < 3 ? ProbeResult.Hop("198.51.100." + ttl, ttl) : ProbeResult.Cannot("198.51.100.3", 2)));
                Assert(s.Level == SummaryLevel.Problem && s.Headline.Contains("hop 3") && s.Headline.Contains("cannot be reached"));
            });
            Run("Summary: max hops", () =>
            {
                var s = TraceSummary.Summarise(Trace((ttl, p) => ProbeResult.Hop("198.51.100." + ttl, 1), new TraceOptions { MaxHops = 8 }));
                Assert(s.Headline == "www.example.com was not reached within 8 hops.", s.Headline);
            });
            Run("Summary: cancelled", () =>
            {
                var cts = new CancellationTokenSource();
                var t = TraceRunner.RunAsync(new ScriptedProber(Path(20)), "x", Dest, null, h => { if (h.Number == 2) cts.Cancel(); }, cts.Token).GetAwaiter().GetResult();
                var s = TraceSummary.Summarise(t);
                Assert(s.Level == SummaryLevel.Stopped && s.Headline == "Stopped after 2 hops.", s.Headline);
            });
            Run("Biggest jump found and worded", () =>
            {
                // hop times 5, 7, 9, 60, 62: the rise of 51 ms happens at hop 4.
                int[] ms = { 5, 7, 9, 60, 62 };
                var s = TraceSummary.Summarise(Trace((ttl, p) => ttl == 5 ? ProbeResult.Done("192.0.2.80", ms[4]) : ProbeResult.Hop("198.51.100." + ttl, ms[ttl - 1])));
                Assert(s.BiggestJumpHop == 4 && Math.Abs(s.BiggestJumpMs - 51) < 0.01);
                Assert(s.Notes.Any(n => n.StartsWith("Most of the delay is added at hop 4")));
            });
            Run("Jump is measured against the last answering hop, across silent hops", () =>
            {
                int[] ms = { 5, 0, 0, 80 };
                var s = TraceSummary.Summarise(Trace((ttl, p) => ttl == 4 ? ProbeResult.Done("192.0.2.80", 80) : ttl == 1 ? ProbeResult.Hop("198.51.100.1", 5) : ProbeResult.Silent));
                Assert(s.BiggestJumpHop == 4, "jump hop " + s.BiggestJumpHop);
            });
            Run("Small rises are not reported as a jump", () =>
            {
                var s = TraceSummary.Summarise(Trace(Path(2))); // 10 ms then 20 ms
                Assert(s.BiggestJumpHop == null && !s.Notes.Any(n => n.Contains("Most of the delay")));
            });
            Run("Jump on the first hop counts (slow link to the router)", () =>
            {
                var s = TraceSummary.Summarise(Trace((ttl, p) => ttl == 1 ? ProbeResult.Hop("192.168.1.1", 45) : ProbeResult.Done("192.0.2.80", 46)));
                Assert(s.BiggestJumpHop == 1);
            });
            Run("Latency that falls again is ignored", () =>
            {
                int[] ms = { 90, 20, 22 };
                var s = TraceSummary.Summarise(Trace((ttl, p) => ttl == 3 ? ProbeResult.Done("192.0.2.80", 22) : ProbeResult.Hop("198.51.100." + ttl, ms[ttl - 1])));
                Assert(s.BiggestJumpHop == 1);
            });

            // ---- formatting and report ----
            Run("Probe formatting: *, <1 and numbers", () =>
            {
                Assert(TraceSummary.FormatProbe(null) == "*" && TraceSummary.FormatProbe(0) == "<1" && TraceSummary.FormatProbe(14) == "14");
            });
            Run("Times text for answered and silent hops", () =>
            {
                var t = Trace(Path(4, 2));
                Assert(TraceSummary.FormatTimes(t.Hops[0]) == "10  11  12 ms", TraceSummary.FormatTimes(t.Hops[0]));
                Assert(TraceSummary.FormatTimes(t.Hops[1]) == "*  *  *");
            });
            Run("Report is plain text with headline and every hop", () =>
            {
                var t = Trace(Path(4, 2));
                var r = TraceSummary.Report(t, TraceSummary.Summarise(t), "1.0.0", "2026-12-20 10:00");
                Assert(r.Contains("Route to www.example.com (192.0.2.80)") && r.Contains("Reached www.example.com in 4 hops"));
                Assert(r.Contains("No answer") && r.Split('\n').Count(l => l.Length > 0 && char.IsDigit(l[0])) == 4);
                Assert(!r.Contains("\u2014"));
            });

            // ---- samples ----
            Run("Sample mode is off unless a name is given", () => Assert(Samples.Get(null) == null && Samples.Get("") == null));
            Run("Sample 1 reaches the destination via documentation addresses only", () =>
            {
                var s = Samples.Get("1");
                var t = TraceRunner.RunAsync(s.Prober, s.Host, s.Destination, null, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(t.Outcome == TraceOutcome.Reached && t.Hops.Count == 11);
                Assert(t.Hops.Where(h => h.Answered).All(h => { var a = h.Address.ToString(); return a == "192.168.1.1" || a.StartsWith("203.0.113.") || a.StartsWith("198.51.100.") || a.StartsWith("192.0.2."); }));
                var sum = TraceSummary.Summarise(t);
                Assert(sum.BiggestJumpHop == 8 && sum.Notes.Any(n => n.StartsWith("Hops 4\u20135 do not answer")));
            });
            Run("Sample 'stalled' stops after hop 6", () =>
            {
                var s = Samples.Get("stalled");
                var t = TraceRunner.RunAsync(s.Prober, s.Host, s.Destination, null, null, CancellationToken.None).GetAwaiter().GetResult();
                Assert(t.Outcome == TraceOutcome.StoppedSilent);
                Assert(TraceSummary.Summarise(t).Headline.Contains("stops after hop 6"));
            });
            Run("Scripted namer returns names and null", () =>
            {
                var n = new ScriptedNamer(new Dictionary<string, string> { { "192.168.1.1", "router.example.net" } });
                Assert(n.NameAsync(IPAddress.Parse("192.168.1.1"), CancellationToken.None).Result == "router.example.net");
                Assert(n.NameAsync(IPAddress.Parse("192.0.2.9"), CancellationToken.None).Result == null);
            });

            // ---- Net mapping ----
            Run("Destination resolver accepts a literal address without DNS", () =>
                Assert(DestinationResolver.ResolveAsync("192.0.2.5", CancellationToken.None).Result.ToString() == "192.0.2.5"));

            if (args.Contains("--live"))
            {
                Run("LIVE: tracing 127.0.0.1 reaches it in 1 hop", () =>
                {
                    var t = TraceRunner.RunAsync(new PingProber(), "127.0.0.1", IPAddress.Loopback, null, null, CancellationToken.None).GetAwaiter().GetResult();
                    Console.WriteLine("    loopback: outcome " + t.Outcome + ", " + t.Hops.Count + " hop(s)");
                    Assert(t.Outcome == TraceOutcome.Reached && t.Hops.Count == 1);
                });
                Run("LIVE: a public host returns at least one hop", () =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var ip = DestinationResolver.ResolveAsync("www.microsoft.com", CancellationToken.None).Result;
                    Assert(ip != null, "name did not resolve");
                    var t = TraceRunner.RunAsync(new PingProber(), "www.microsoft.com", ip, null, null, CancellationToken.None).GetAwaiter().GetResult();
                    Console.WriteLine("    public trace: outcome " + t.Outcome + ", " + t.Hops.Count + " hop(s), " + t.Hops.Count(h => h.Answered) + " answered, " + sw.Elapsed.TotalSeconds.ToString("0") + " s");
                    Assert(t.Hops.Count >= 1);
                });
                Run("LIVE: cancelling stops a real trace quickly", () =>
                {
                    var cts = new CancellationTokenSource(1500);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var t = TraceRunner.RunAsync(new PingProber(), "192.0.2.1", IPAddress.Parse("192.0.2.1"), null, null, cts.Token).GetAwaiter().GetResult();
                    Console.WriteLine("    cancel: outcome " + t.Outcome + " after " + sw.ElapsedMilliseconds + " ms");
                    Assert(t.Outcome == TraceOutcome.Cancelled && sw.ElapsedMilliseconds < 4000);
                });
            }

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        /// <summary>Makes every hop where the condition is true silent.</summary>
        private static Func<int, int, ProbeResult> Compose(this Func<int, int, ProbeResult> inner, Func<int, bool> silentWhen) =>
            (ttl, p) => silentWhen(ttl) ? ProbeResult.Silent : inner(ttl, p);

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL " + name + ": " + ex.Message); }
        }

        private static void Assert(bool condition, string detail = "") { if (!condition) throw new Exception("assertion failed " + detail); }
    }
}
