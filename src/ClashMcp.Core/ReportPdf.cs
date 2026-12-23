using System.Globalization;

namespace ClashMcp.Core;

/// <summary>Writes the report for the meeting as a PDF on A4 pages, in Italian, with its pictures. Pure.</summary>
public static class ReportPdf
{
    const double Left = 42, Width = PdfWriter.PageWidth - 2 * Left, Top = 46, Bottom = PdfWriter.PageHeight - 56;
    const double Body = 9.5, Small = 8.5, Lead = 1.3;
    static readonly Severity[] Order = { Severity.Critical, Severity.Major, Severity.Minor, Severity.Negligible, Severity.Unclassified };
    static readonly (byte, byte, byte) Gray = (90, 90, 90), Head = (235, 235, 235);

    sealed class Layout
    {
        public readonly PdfWriter Pdf = new();
        public double Y;

        public Layout() { Pdf.NewPage(); Y = Top; }

        public void Need(double height)
        {
            if (Y + height <= Bottom) return;
            Pdf.NewPage();
            Y = Top;
        }

        public void Gap(double h) => Y += h;

        /// <param name="keep">Room wanted under the heading on the same page: a heading is never alone at the bottom.</param>
        public void Heading(string text, double keep = 110)
        {
            Need(35 + keep);
            Y += 10;
            Y += 13;
            Pdf.Text(Left, Y, text, 13, bold: true);
            Y += 4;
            Pdf.Line(Left, Y, Left + Width, Y, 1.2);
            Y += 8;
        }

        public void Paragraph(string text, double size = Body, bool bold = false, (byte, byte, byte)? color = null, double indent = 0)
        {
            foreach (string line in PdfWriter.Wrap(text, Width - indent, size, bold))
            {
                Need(size * Lead);
                Y += size * Lead;
                Pdf.Text(Left + indent, Y - size * 0.25, line, size, bold, color);
            }
            Y += 3;
        }

        /// <summary>A table with a header repeated on each page; each row may have a light colour behind it.</summary>
        public void Table(string[] headers, double[] widths, bool[] right, IEnumerable<(string[] Cells, (byte, byte, byte)? Fill)> rows)
        {
            double scale = Width / widths.Sum();
            double[] w = widths.Select(x => x * scale).ToArray();
            const double pad = 3;

            double RowHeight(string[] cells, bool bold) =>
                cells.Select((c, i) => PdfWriter.Wrap(c, w[i] - 2 * pad, Small, bold).Count).Max() * Small * Lead + 2 * pad;

            void Row(string[] cells, (byte, byte, byte)? fill, bool bold)
            {
                double h = RowHeight(cells, bold), x = Left;
                if (fill is (byte, byte, byte) f) Pdf.Fill(Left, Y, Width, h, f);
                for (int i = 0; i < cells.Length; i++)
                {
                    List<string> lines = PdfWriter.Wrap(cells[i], w[i] - 2 * pad, Small, bold);
                    for (int l = 0; l < lines.Count; l++)
                    {
                        double tx = right[i] ? x + w[i] - pad - PdfWriter.Measure(lines[l], Small, bold) : x + pad;
                        Pdf.Text(tx, Y + pad + (l + 1) * Small * Lead - Small * 0.3, lines[l], Small, bold);
                    }
                    Pdf.Frame(x, Y, w[i], h);
                    x += w[i];
                }
                Y += h;
            }

            double headH = RowHeight(headers, true);
            bool first = true;
            foreach ((string[] cells, (byte, byte, byte)? fill) in rows)
            {
                double h = RowHeight(cells, false);
                if (first || Y + h > Bottom)
                {
                    Need(headH + h);
                    Row(headers, Head, true);
                    first = false;
                }
                Row(cells, fill, false);
            }
            if (first) return;
            Y += 6;
        }

        /// <summary>A picture on the left and its text on the right, kept on one page.</summary>
        public void Card(byte[] picture, IReadOnlyList<(string Text, bool Bold)> lines)
        {
            const double imageW = 230, imageH = 150, gap = 12;
            double textW = Width - imageW - gap;
            var wrapped = lines.SelectMany(l => PdfWriter.Wrap(l.Text, textW, Body, l.Bold).Select(t => (t, l.Bold))).ToList();
            double textH = wrapped.Count * Body * Lead;
            Need(Math.Max(imageH, textH) + 10);
            double used = Pdf.Image(picture, Left, Y, imageW, imageH);
            double ty = Y;
            foreach ((string t, bool bold) in wrapped)
            {
                ty += Body * Lead;
                Pdf.Text(Left + imageW + gap, ty - Body * 0.25, t, Body, bold);
            }
            Y += Math.Max(used, textH) + 10;
        }
    }

    static string Day(DateTime d) => d.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static byte[] Write(ReportData d)
    {
        var o = new Layout();
        PdfWriter pdf = o.Pdf;

        // ---- title
        o.Y += 18;
        foreach (string line in PdfWriter.Wrap(d.Title, Width, 18, true))
        {
            pdf.Text(Left, o.Y, line, 18, bold: true);
            o.Y += 22;
        }
        o.Y -= 8;
        o.Paragraph("Modello di riferimento: " + d.Model, Body + 0.5, bold: true);
        o.Paragraph($"{Day(d.At)} · preparato da {d.Author}", Body, color: Gray);
        if (d.Links.Count > 0) o.Paragraph("Modelli collegati coinvolti: " + string.Join(", ", d.Links), Body, color: Gray);

        // ---- the numbers
        o.Heading("Situazione");
        var tiles = new List<(int N, string Label, (byte, byte, byte)? Fill)> { (d.Open.Values.Sum(), "interferenze aperte", null) };
        foreach (Severity s in Order)
            if (ReportWriter.Count(d.Open, s) is int n && n > 0) tiles.Add((n, ReportWriter.SeverityName(s).ToLowerInvariant(), Palette.Light(s)));
        if (d.Accepted > 0) tiles.Add((d.Accepted, "accettate", null));
        const double tileW = 96, tileH = 40, tileGap = 8;
        double tx = Left;
        o.Need(tileH + 8);
        foreach ((int n, string label, (byte, byte, byte)? fill) in tiles)
        {
            if (tx + tileW > Left + Width) { tx = Left; o.Y += tileH + tileGap; o.Need(tileH + 8); }
            if (fill is (byte, byte, byte) f) pdf.Fill(tx, o.Y, tileW, tileH, f);
            pdf.Frame(tx, o.Y, tileW, tileH);
            pdf.Text(tx + 7, o.Y + 19, n.ToString(CultureInfo.InvariantCulture), 16, bold: true);
            pdf.Text(tx + 7, o.Y + 32, label, Small);
            tx += tileW + tileGap;
        }
        o.Y += tileH + 10;

        if (d.Changes is ChangeReport c)
        {
            string text = $"Dal {Day(c.Since)}: {c.New} nuove, {c.Resolved} risolte, {c.Reopened} riaperte, {c.Accepted} accettate";
            if (c.OpenThen is int then) text += $". Aperte allora: {then}, aperte ora: {c.OpenNow}";
            o.Paragraph(text + ".");
        }

        if (d.Tests.Count > 0)
        {
            string[] head = new[] { "Controllo", "Ultimo lancio", "Aperte" }.Concat(Order.Select(ReportWriter.SeverityName)).ToArray();
            double[] widths = { 150, 62, 44, 44, 52, 40, 60, 60 };
            bool[] right = { false, false, true, true, true, true, true, true };
            o.Table(head, widths, right, d.Tests.Select(t => (
                new[] { t.Name, t.LastRun is DateTime run ? Day(run) : "mai", t.Open.ToString(CultureInfo.InvariantCulture) }
                    .Concat(Order.Select(s => ReportWriter.Count(t.BySeverity, s) is int n && n > 0 ? n.ToString(CultureInfo.InvariantCulture) : "")).ToArray(),
                ((byte, byte, byte)?)null)));
        }

        // ---- what to decide
        o.Heading("Da decidere in riunione");
        if (d.Waiting.Count > 0)
        {
            o.Paragraph("Proposte in attesa di approvazione:");
            foreach (string w in d.Waiting) o.Paragraph("• " + w, indent: 8);
        }
        if (d.ToDecide.Count == 0) o.Paragraph("Nessuna interferenza critica o importante aperta.");
        else
        {
            o.Table(new[] { "Gravità", "Elementi (ID)", "Modello", "Livello", "Controllo", "Responsabile", "Nota" },
                new double[] { 52, 142, 82, 50, 60, 70, 70 }, new bool[7],
                d.ToDecide.Select(k =>
                {
                    string elements = k.A.Label() + (ReportWriter.TwoElements(k) ? "\n" + k.B.Label() : "");
                    if (ReportWriter.FindingText(k) is string finding) elements += "\n" + finding;
                    return (new[] { ReportWriter.SeverityName(k.Severity), elements, ReportWriter.ModelsOf(k, d.Model).Replace(" / ", "\n"), k.Level() ?? "", k.Test, k.Assignee ?? "", k.Note ?? "" },
                            Palette.Light(k.Severity));
                }));
            if (d.ToDecideTotal > d.ToDecide.Count)
                o.Paragraph($"Sono le prime {d.ToDecide.Count} di {d.ToDecideTotal} tra critiche e importanti.", Small, color: Gray);

            List<Clash> shown = d.ToDecide.Where(k => d.Pictures.ContainsKey(k.Key) && PdfWriter.JpegSize(d.Pictures[k.Key]) is not null).ToList();
            if (shown.Count > 0)
            {
                o.Gap(6);
                o.Need(Body * Lead + 170); // with the first picture
                o.Paragraph("Le interferenze nel modello", Body + 1, bold: true);
                int i = 0;
                foreach (Clash k in shown)
                {
                    var lines = new List<(string, bool)>
                    {
                        ($"{++i}. {ReportWriter.SeverityName(k.Severity)}", true),
                        (k.A.Label() + " — " + ReportWriter.ModelOf(k.A, d.Model), false),
                    };
                    if (ReportWriter.TwoElements(k)) lines.Add(("contro " + k.B.Label() + " — " + ReportWriter.ModelOf(k.B, d.Model), false));
                    if (ReportWriter.FindingText(k) is string finding) lines.Add((finding, false));
                    if (k.Level() is string level) lines.Add(("Livello: " + level, false));
                    lines.Add(("Controllo: " + k.Test, false));
                    if (!string.IsNullOrWhiteSpace(k.Assignee)) lines.Add(("Responsabile: " + k.Assignee, false));
                    if (!string.IsNullOrWhiteSpace(k.Note)) lines.Add(("Nota: " + k.Note, false));
                    o.Card(d.Pictures[k.Key], lines);
                }
            }
        }

        // ---- groups
        if (d.Groups.Count > 0)
        {
            o.Heading("Gruppi principali");
            bool views = d.Groups.Any(g => g.View is not null);
            var head = new List<string> { "Elemento (ID)", "Controllo", "Livello", "Interf.", "Più grave", "Responsabile", "Modelli" };
            var widths = new List<double> { 104, 58, 46, 34, 50, 74, 92 };
            if (views) { head.Add("Vista nel modello"); widths.Add(96); }
            o.Table(head.ToArray(), widths.ToArray(), head.Select(h => h == "Interf.").ToArray(),
                d.Groups.Select(g =>
                {
                    var cells = new List<string> { g.Label, g.Test, g.Level ?? "", g.Count.ToString(CultureInfo.InvariantCulture), ReportWriter.SeverityName(g.Worst), g.Assignee ?? "", string.Join("\n", g.Models) };
                    if (views) cells.Add(g.View ?? "");
                    return (cells.ToArray(), Palette.Light(g.Worst));
                }));
            foreach (ReportGroup g in d.Groups.Where(g => g.Picture is not null && PdfWriter.JpegSize(g.Picture) is not null))
            {
                var lines = new List<(string, bool)>
                {
                    (g.Label, true),
                    ($"{g.Count} interferenze · la più grave {ReportWriter.SeverityName(g.Worst).ToLowerInvariant()}", false),
                    ("Controllo: " + g.Test, false),
                };
                if (g.Models.Count > 0) lines.Add(("Modelli: " + string.Join(", ", g.Models), false));
                if (g.Level is not null) lines.Add(("Livello: " + g.Level, false));
                if (!string.IsNullOrWhiteSpace(g.Assignee)) lines.Add(("Responsabile: " + g.Assignee, false));
                if (g.View is not null) lines.Add(("Vista nel modello: " + g.View, false));
                o.Card(g.Picture!, lines);
            }
        }

        // ---- changes made to the model
        if (d.History.Count > 0)
        {
            o.Heading("Modifiche al modello");
            o.Paragraph($"{d.HistoryTotal} modifiche fatte con Clash-MCP nel periodo.");
            o.Table(new[] { "N.", "Data", "Chi", "Tipo", "Cosa", "Elementi (ID)" }, new double[] { 26, 56, 64, 72, 190, 110 },
                new[] { true, false, false, false, false, false },
                d.History.Select(r => (new[] { r.Number.ToString(CultureInfo.InvariantCulture), Day(r.At), r.By, HistoryText.KindName(r.Kind) + (r.Undone ? " (annullata)" : ""),
                                               r.Summary, HistoryText.Ids(r.Changed.Concat(r.Created)) }, ((byte, byte, byte)?)null)));
            if (d.HistoryTotal > d.History.Count)
                o.Paragraph($"Sono le ultime {d.History.Count}: lo storico completo si chiede a Claude.", Small, color: Gray);
        }

        // ---- openings
        if (d.Openings is { Total: > 0 } holes)
        {
            o.Heading("Richiesta fori");
            string text = $"{holes.Total} attraversamenti in {holes.Hosts} elementi: " +
                          string.Join(", ", holes.ByHostKind.Select(p => $"{ReportWriter.HostName(p.Key).ToLowerInvariant()} {p.Value}")) + ".";
            int sealing = holes.Groups.Where(g => g.Host.FireRating is not null).Sum(g => g.Count);
            if (sealing > 0) text += $" Di questi, {sealing} attraversano elementi con resistenza al fuoco e vanno sigillati.";
            o.Paragraph(text);
            o.Table(new[] { "Elemento attraversato (ID)", "Modello", "Tipo", "Livello", "Resistenza al fuoco", "Fori" },
                new double[] { 170, 90, 60, 60, 80, 36 }, new[] { false, false, false, false, false, true },
                holes.Groups.Take(25).Select(g => (
                    new[] { $"{g.Host.Category} {g.Host.Name} [{g.Host.Id}]".Replace("  ", " "), g.Host.Document.Length == 0 ? d.Model : g.Host.Document,
                            ReportWriter.HostName(g.HostKind), g.Host.Level ?? "", g.Host.FireRating ?? "", g.Count.ToString(CultureInfo.InvariantCulture) },
                    ((byte, byte, byte)?)null)));
            if (holes.Groups.Count > 25)
                o.Paragraph($"Sono i primi 25 elementi di {holes.Groups.Count}: l'elenco completo è nella tabella esportata.", Small, color: Gray);
        }

        // ---- buried networks
        if (d.Buried.Count > 0)
        {
            o.Heading("Reti interrate");
            o.Table(new[] { "Rilievo", "Aperti" }, new double[] { 300, 60 }, new[] { false, true },
                d.Buried.OrderByDescending(p => p.Value).Select(p => (new[] { ReportWriter.FindingName(p.Key), p.Value.ToString(CultureInfo.InvariantCulture) }, ((byte, byte, byte)?)null)));
        }

        o.Gap(12);
        o.Paragraph(ReportWriter.Closing, Small, color: Gray);

        // ---- footers, now that the pages are counted
        for (int i = 0; i < pdf.PageCount; i++)
        {
            pdf.OnPage(i);
            pdf.Line(Left, Bottom + 14, Left + Width, Bottom + 14, 0.5, 150);
            string foot = $"{d.Title} · {d.Model} · {Day(d.At)}";
            if (PdfWriter.Measure(foot, 7.5) > Width - 80) foot = PdfWriter.Wrap(foot, Width - 90, 7.5)[0] + " …";
            pdf.Text(Left, Bottom + 26, foot, 7.5, color: Gray);
            string page = $"pagina {i + 1} di {pdf.PageCount}";
            pdf.Text(Left + Width - PdfWriter.Measure(page, 7.5), Bottom + 26, page, 7.5, color: Gray);
        }
        return pdf.ToBytes(d.Title, d.At);
    }
}
