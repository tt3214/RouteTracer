using System;
using System.Drawing;
using System.Windows.Forms;
using RouteTracer.Core;
using WUH.Shared;

namespace RouteTracer.UI
{
    /// <summary>
    /// The hop list: an owner-drawn details list in the shared theme, with a latency bar in the last column.
    /// Item.Tag holds the <see cref="Hop"/>. Columns: hop, address, host name, times, latency bar.
    /// </summary>
    public sealed class TraceListView : ListView
    {
        private readonly Theme _theme;
        private readonly float _scale;
        private readonly int _fixedWidths;

        /// <summary>Latency that fills the whole bar. Never below 50 ms, so tiny delays do not look huge.</summary>
        public double ScaleMs { get; private set; } = 50;
        public int? HighlightHop { get; set; }

        public TraceListView(Theme theme, float scale)
        {
            _theme = theme;
            _scale = scale;
            View = View.Details;
            FullRowSelect = true;
            HideSelection = true;
            MultiSelect = false;
            BorderStyle = BorderStyle.FixedSingle;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            BackColor = theme.InputBackground;
            ForeColor = theme.Text;
            OwnerDraw = true;
            DoubleBuffered = true;
            Font = new Font("Segoe UI", 9.5f);
            // A tiny image list is the supported way to set the row height of a details list.
            SmallImageList = new ImageList { ImageSize = new Size(1, S(26)) };

            AddColumn("Hop", 46);
            AddColumn("Address", 128);
            AddColumn("Host name", 196);
            AddColumn("Times (ms)", 118);
            AddColumn("Delay", 100);
            _fixedWidths = S(46 + 128 + 196 + 118);
            AccessibleName = "Hops";
        }

        private int S(int px) => (int)Math.Round(px * _scale);
        private void AddColumn(string title, int width) => Columns.Add(title, S(width));

        public void AddHop(Hop hop)
        {
            var item = new ListViewItem(hop.Number.ToString());
            item.Tag = hop;
            item.SubItems.Add("");
            item.SubItems.Add("");
            item.SubItems.Add("");
            item.SubItems.Add("");
            Fill(item, hop);
            Items.Add(item);
            item.EnsureVisible();
            Rescale();
        }

        public void RefreshHop(Hop hop)
        {
            foreach (ListViewItem item in Items)
                if (ReferenceEquals(item.Tag, hop)) { Fill(item, hop); return; }
        }

        private static void Fill(ListViewItem item, Hop hop)
        {
            item.SubItems[1].Text = hop.Answered ? hop.Address.ToString() : "*";
            item.SubItems[2].Text = !hop.Answered ? "No answer" : hop.HostName ?? "";
            item.SubItems[3].Text = TraceSummary.FormatTimes(hop).Replace(" ms", "");
            item.SubItems[4].Text = hop.AvgMs.HasValue ? TraceSummary.FormatMs(hop.AvgMs.Value).Replace("under 1 ms", "<1 ms") : "";
            item.SubItems[2].Name = item.SubItems[2].Text;
            var parts = new System.Collections.Generic.List<string> { "Hop " + hop.Number };
            parts.Add(hop.Answered ? hop.Address.ToString() : "no answer");
            if (hop.AvgMs.HasValue) parts.Add(item.SubItems[4].Text);
            item.Name = string.Join(", ", parts);
        }

        private void Rescale()
        {
            double max = 50;
            foreach (ListViewItem item in Items)
                if (((Hop)item.Tag).AvgMs is double a && a > max) max = a;
            if (Math.Abs(max - ScaleMs) > 0.01) { ScaleMs = max; Invalidate(); }
        }

        public void Reset()
        {
            Items.Clear();
            ScaleMs = 50;
            HighlightHop = null;
        }

        public void FillLastColumn()
        {
            if (Columns.Count == 5 && IsHandleCreated)
                Columns[4].Width = Math.Max(S(120), ClientSize.Width - _fixedWidths);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); FillLastColumn(); }
        protected override void OnClientSizeChanged(EventArgs e) { base.OnClientSizeChanged(e); FillLastColumn(); }

        protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
        {
            using (var bg = new SolidBrush(_theme.Surface)) e.Graphics.FillRectangle(bg, e.Bounds);
            using (var line = new Pen(_theme.Border)) e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            using (var font = new Font(Font, FontStyle.Bold))
                TextRenderer.DrawText(e.Graphics, e.Header.Text, font, Rectangle.Inflate(e.Bounds, -6, 0), _theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void OnDrawItem(DrawListViewItemEventArgs e) { }

        protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
        {
            var hop = (Hop)e.Item.Tag;
            var g = e.Graphics;
            using (var bg = new SolidBrush(_theme.InputBackground)) g.FillRectangle(bg, e.Bounds);
            using (var line = new Pen(_theme.Surface)) g.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            var color = e.ColumnIndex == 0 || e.ColumnIndex == 1 ? _theme.Text : _theme.MutedText;
            if (!hop.Answered && e.ColumnIndex > 0) color = _theme.MutedText;
            const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

            if (e.ColumnIndex < 4)
            {
                // Column 0 reports the bounds of the whole row, so use the real column width.
                var cell = e.ColumnIndex == 0 ? new Rectangle(e.Bounds.Left, e.Bounds.Top, Columns[0].Width, e.Bounds.Height) : e.Bounds;
                TextRenderer.DrawText(g, e.SubItem.Text, Font, Rectangle.Inflate(cell, -6, 0), color, _theme.InputBackground, flags | TextFormatFlags.Left);
                return;
            }

            // Latency bar plus the average as text on the right.
            var labelWidth = S(56);
            var area = new Rectangle(e.Bounds.Left + S(6), e.Bounds.Top, e.Bounds.Width - S(12), e.Bounds.Height);
            var avg = hop.AvgMs;
            if (avg.HasValue)
            {
                var barMax = Math.Max(S(10), area.Width - labelWidth - S(6));
                var w = (int)Math.Max(S(3), Math.Round(barMax * Math.Min(1.0, avg.Value / ScaleMs)));
                var bar = new Rectangle(area.Left, e.Bounds.Top + (e.Bounds.Height - S(10)) / 2, w, S(10));
                var fill = HighlightHop == hop.Number ? _theme.Warning : _theme.Primary;
                using (var b = new SolidBrush(fill)) g.FillRectangle(b, bar);
                TextRenderer.DrawText(g, e.SubItem.Text, Font, new Rectangle(area.Right - labelWidth, e.Bounds.Top, labelWidth, e.Bounds.Height),
                    HighlightHop == hop.Number ? _theme.Warning : _theme.MutedText, _theme.InputBackground, flags | TextFormatFlags.Right);
            }
        }
    }
}
