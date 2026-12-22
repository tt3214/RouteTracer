using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using RouteTracer.Core;
using RouteTracer.Net;
using WUH.Shared;

namespace RouteTracer.UI
{
    public sealed class MainForm : UtilityForm
    {
        private readonly TextBox _input;
        private readonly Button _traceButton;
        private readonly Button _stopButton;
        private readonly Button _copyButton;
        private readonly StatusPanel _summary;
        private readonly TraceListView _list;
        private CancellationTokenSource _cts;
        private TraceResult _trace;
        private TraceSummary _traceSummary;
        private readonly string _sampleName = Environment.GetEnvironmentVariable("WUH_SAMPLE");

        public MainForm() : base("Route Tracer", "See the path your internet traffic takes, one hop at a time.", 700)
        {
            Root.Controls.Add(FieldLabel("Website or IP address"));

            _input = new TextBox
            {
                Text = Samples.Get(_sampleName) != null ? Samples.Get(_sampleName).Host : HostInput.DefaultHost,
                Font = new Font("Segoe UI", 11f),
                BackColor = Theme.InputBackground,
                ForeColor = Theme.Text,
                BorderStyle = BorderStyle.FixedSingle,
                Width = ContentWidth - S(96 + 80 + 16),
                Margin = new Padding(0, S(1), S(8), 0),
                AccessibleName = "Website or IP address",
            };
            _traceButton = PrimaryButton("Trace", 96);
            _stopButton = SecondaryButton("Stop", 80);
            _stopButton.Enabled = false;
            _traceButton.Margin = new Padding(0, 0, S(8), 0);
            _stopButton.Margin = Padding.Empty;
            var inputRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, FlowDirection = FlowDirection.LeftToRight };
            inputRow.Controls.Add(_input);
            inputRow.Controls.Add(_traceButton);
            inputRow.Controls.Add(_stopButton);
            Root.Controls.Add(inputRow);
            Root.Controls.Add(HintLabel("A web address such as https://www.example.com is fine: Route Tracer removes everything except the name."));

            _summary = NewStatusPanel();
            _summary.Margin = new Padding(0, S(4), 0, S(12));
            _summary.Show(StatusKind.Info, "Select Trace to see each stop between this PC and the destination.");
            Root.Controls.Add(_summary);

            _list = new TraceListView(Theme, UiScale) { Width = ContentWidth, Height = S(352), Margin = new Padding(0, 0, 0, S(12)) };
            Root.Controls.Add(_list);

            _copyButton = SecondaryButton("Copy results", 120);
            _copyButton.Enabled = false;
            var close = SecondaryButton("Close");
            _traceButton.Click += async (s, e) => await TraceAsync();
            _stopButton.Click += (s, e) => _cts?.Cancel();
            _copyButton.Click += (s, e) => CopyResults();
            close.Click += (s, e) => Close();
            Root.Controls.Add(ButtonRow(close, _copyButton));
            Root.Controls.Add(FooterLabel(
                "Version " + Version + "  ·  Sends small test messages (pings) towards the address you enter, and asks your DNS server for router names. " +
                "Nothing is installed or changed. Copied results contain the real addresses shown here, so check them before sharing."));
            AcceptButton = _traceButton;
            CancelButton = close;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (Samples.Get(_sampleName) != null) await TraceAsync(); // sample mode runs by itself, for screenshots
            else _input.Focus();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _cts?.Cancel();
            base.OnFormClosing(e);
        }

        private async Task TraceAsync()
        {
            if (_cts != null) return;
            var parsed = HostInput.Normalise(_input.Text);
            if (!parsed.IsValid)
            {
                _summary.Show(StatusKind.Warning, parsed.Error);
                _input.Focus();
                return;
            }
            _input.Text = parsed.Host;

            var sample = Samples.Get(_sampleName);
            var prober = sample?.Prober ?? new PingProber();
            var namer = sample?.Namer ?? new DnsHopNamer();

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            SetRunning(true);
            _list.Reset();
            _trace = null;
            _traceSummary = null;
            _copyButton.Enabled = false;
            _summary.Show(StatusKind.Progress, "Finding " + parsed.Host + "…");

            try
            {
                var destination = sample?.Destination ?? await DestinationResolver.ResolveAsync(parsed.Host, token);
                if (destination == null)
                {
                    _summary.Show(StatusKind.Error, "Could not find \"" + parsed.Host + "\".", "Check the spelling and your internet connection, then try again.");
                    return;
                }
                _summary.Show(StatusKind.Progress, "Tracing the route to " + parsed.Host + "…", "Each hop appears as soon as it answers. This can take up to a minute.");

                var trace = await TraceRunner.RunAsync(prober, parsed.Host, destination, new TraceOptions(), hop =>
                {
                    _list.AddHop(hop);
                    if (hop.Answered) _ = NameHopAsync(namer, hop, token);
                }, token);

                _trace = trace;
                _traceSummary = TraceSummary.Summarise(trace);
                _list.HighlightHop = _traceSummary.BiggestJumpHop;
                _list.Invalidate();
                var kind = _traceSummary.Level == SummaryLevel.Good ? StatusKind.Success
                    : _traceSummary.Level == SummaryLevel.Problem ? StatusKind.Error
                    : _traceSummary.Level == SummaryLevel.Notice ? StatusKind.Warning : StatusKind.Info;
                _summary.Show(kind, _traceSummary.Headline, _traceSummary.Notes.Count == 0 ? null : string.Join("\n", _traceSummary.Notes));
                _copyButton.Enabled = trace.Hops.Count > 0;
            }
            catch (OperationCanceledException)
            {
                _summary.Show(StatusKind.Info, "Stopped.");
            }
            catch (Exception ex)
            {
                _summary.Show(StatusKind.Error, "The trace could not be completed.", ex.GetType().Name);
            }
            finally
            {
                _cts?.Dispose();
                _cts = null;
                if (!IsDisposed) SetRunning(false);
            }
        }

        private void SetRunning(bool running)
        {
            _traceButton.Enabled = !running;
            _stopButton.Enabled = running;
            _input.Enabled = !running;
            if (running) _stopButton.Focus();
        }

        /// <summary>Looks up a router's name in the background and fills it in when it arrives.</summary>
        private async Task NameHopAsync(IHopNamer namer, Hop hop, CancellationToken token)
        {
            try
            {
                var name = await namer.NameAsync(hop.Address, token);
                if (name == null || IsDisposed) return;
                hop.HostName = name;
                _list.RefreshHop(hop);
                _list.Invalidate();
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }

        private void CopyResults()
        {
            if (_trace == null) return;
            try
            {
                Clipboard.SetText(TraceSummary.Report(_trace, _traceSummary, Version, DateTime.Now.ToString("yyyy-MM-dd HH:mm")));
                _copyButton.Text = "Copied";
                var t = new System.Windows.Forms.Timer { Interval = 2000 };
                t.Tick += (s, e) => { _copyButton.Text = "Copy results"; t.Dispose(); };
                t.Start();
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Clipboard busy: try again.
            }
        }
    }
}
