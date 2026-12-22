using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RouteTracer.Core
{
    public enum SummaryLevel { Good, Notice, Problem, Stopped }

    /// <summary>The plain-English result shown under the hop list.</summary>
    public sealed class TraceSummary
    {
        public SummaryLevel Level { get; set; }
        public string Headline { get; set; }
        /// <summary>Extra lines (silent hops, biggest delay). Empty when there is nothing to add.</summary>
        public List<string> Notes { get; } = new List<string>();
        /// <summary>The hop where the latency grows the most, or null when no jump is worth mentioning.</summary>
        public int? BiggestJumpHop { get; set; }
        public double BiggestJumpMs { get; set; }

        /// <summary>A rise of less than this is normal and not worth pointing out.</summary>
        public const double MinimumJumpMs = 20;

        public static TraceSummary Summarise(TraceResult trace)
        {
            var s = new TraceSummary();
            var hops = trace.Hops;
            var host = trace.Host;
            var lastAnswered = hops.LastOrDefault(h => h.Answered);

            switch (trace.Outcome)
            {
                case TraceOutcome.Reached:
                    var end = hops.Last();
                    s.Level = SummaryLevel.Good;
                    s.Headline = "Reached " + host + " in " + Plural(end.Number, "hop") + ", " + FormatMs(end.AvgMs ?? 0);
                    break;
                case TraceOutcome.Unreachable:
                    s.Level = SummaryLevel.Problem;
                    s.Headline = "The route ends at hop " + hops.Last().Number + ": the router there reports that " + host + " cannot be reached.";
                    break;
                case TraceOutcome.StoppedSilent:
                    if (lastAnswered == null)
                    {
                        s.Level = SummaryLevel.Problem;
                        s.Headline = "Nothing answered along the way. Your internet connection may be down, or a firewall may block this test.";
                    }
                    else
                    {
                        s.Level = SummaryLevel.Notice;
                        s.Headline = "The route stops after hop " + lastAnswered.Number + ": a router or firewall is not answering.";
                        s.Notes.Add(host + " may still be online. Many servers and firewalls ignore this kind of test.");
                    }
                    break;
                case TraceOutcome.MaxHops:
                    s.Level = SummaryLevel.Notice;
                    s.Headline = host + " was not reached within " + hops.Count + " hops.";
                    break;
                default:
                    s.Level = SummaryLevel.Stopped;
                    s.Headline = hops.Count == 0 ? "Stopped before the first hop." : "Stopped after " + Plural(hops.Count, "hop") + ".";
                    break;
            }

            var silent = SilentGaps(hops);
            if (silent.Count > 0) s.Notes.Insert(0, SilentNote(silent));

            FindBiggestJump(hops, s);
            if (s.BiggestJumpHop.HasValue)
                s.Notes.Add("Most of the delay is added at hop " + s.BiggestJumpHop + " (about " + Math.Round(s.BiggestJumpMs).ToString(CultureInfo.InvariantCulture) + " ms more than the hop before).");
            return s;
        }

        /// <summary>Silent hops that have answering hops after them (a silent tail is not a "gap").</summary>
        internal static List<int> SilentGaps(List<Hop> hops)
        {
            var lastAnswered = hops.FindLastIndex(h => h.Answered);
            var gaps = new List<int>();
            for (var i = 0; i < lastAnswered; i++) if (!hops[i].Answered) gaps.Add(hops[i].Number);
            return gaps;
        }

        internal static string SilentNote(List<int> numbers)
        {
            var ranges = new List<string>();
            for (var i = 0; i < numbers.Count;)
            {
                var j = i;
                while (j + 1 < numbers.Count && numbers[j + 1] == numbers[j] + 1) j++;
                ranges.Add(j == i ? numbers[i].ToString(CultureInfo.InvariantCulture) : numbers[i] + "\u2013" + numbers[j]);
                i = j + 1;
            }
            var single = numbers.Count == 1;
            return (single ? "Hop " : "Hops ") + JoinAnd(ranges) + (single ? " does not answer" : " do not answer") + ", which is normal for some routers.";
        }

        private static string JoinAnd(List<string> parts) =>
            parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts.Last();

        private static void FindBiggestJump(List<Hop> hops, TraceSummary s)
        {
            double previous = 0, best = 0;
            foreach (var h in hops)
            {
                if (!h.AvgMs.HasValue) continue;
                var rise = h.AvgMs.Value - previous;
                if (rise > best) { best = rise; s.BiggestJumpHop = h.Number; }
                previous = h.AvgMs.Value;
            }
            if (best < MinimumJumpMs) { s.BiggestJumpHop = null; s.BiggestJumpMs = 0; }
            else s.BiggestJumpMs = best;
        }

        public static string FormatMs(double ms) =>
            ms < 0.5 ? "under 1 ms" : Math.Round(ms).ToString(CultureInfo.InvariantCulture) + " ms";

        /// <summary>Compact time for one probe: "12", "&lt;1" or "*".</summary>
        public static string FormatProbe(int? ms) => !ms.HasValue ? "*" : ms.Value < 1 ? "<1" : ms.Value.ToString(CultureInfo.InvariantCulture);

        public static string FormatTimes(Hop h) => string.Join("  ", h.Times.Select(FormatProbe)) + (h.Answered ? " ms" : "");

        private static string Plural(int n, string word) => n + " " + word + (n == 1 ? "" : "s");

        /// <summary>Plain-text copy of the whole result. Contains the addresses shown on screen.</summary>
        public static string Report(TraceResult trace, TraceSummary summary, string version, string when)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Route Tracer " + version + " - " + when);
            sb.AppendLine("Route to " + trace.Host + (trace.Destination != null ? " (" + trace.Destination + ")" : ""));
            sb.AppendLine();
            sb.AppendLine("Hop  Address                  Host name                        Times");
            foreach (var h in trace.Hops)
            {
                var address = h.Answered ? h.Address.ToString() : "*";
                var name = h.Answered ? (h.HostName ?? "") : "No answer";
                sb.AppendLine(h.Number.ToString(CultureInfo.InvariantCulture).PadRight(5) + address.PadRight(25) + name.PadRight(33) + FormatTimes(h));
            }
            sb.AppendLine();
            sb.AppendLine(summary.Headline);
            foreach (var n in summary.Notes) sb.AppendLine(n);
            return sb.ToString().TrimEnd();
        }
    }
}
