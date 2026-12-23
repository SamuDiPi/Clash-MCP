using System.Globalization;
using System.Net;
using System.Text;

namespace ClashMcp.Core;

/// <summary>What goes in the report for a coordination meeting. Gathered by the register, written by <see cref="ReportWriter"/>.</summary>
public sealed class ReportData
{
    public string Title { get; set; } = "";
    /// <summary>The model the register belongs to: the one open in the modelling program.</summary>
    public string Model { get; set; } = "";
    /// <summary>The linked models with elements in open clashes.</summary>
    public List<string> Links { get; set; } = new();
    public string Author { get; set; } = "";
    public DateTime At { get; set; }
    public List<ReportTest> Tests { get; set; } = new();
    /// <summary>Open clashes by severity, accepted ones not counted.</summary>
    public Dictionary<string, int> Open { get; set; } = new();
    public int Accepted { get; set; }
    public ChangeReport? Changes { get; set; }
    public List<ReportGroup> Groups { get; set; } = new();
    /// <summary>The open clashes to decide on: critical and major first.</summary>
    public List<Clash> ToDecide { get; set; } = new();
    public int ToDecideTotal { get; set; }
    /// <summary>A short picture of some of the clashes to decide on, JPEG, by the key of the clash.</summary>
    public Dictionary<string, byte[]> Pictures { get; set; } = new();
    /// <summary>Rules and exclusions that wait for an answer.</summary>
    public List<string> Waiting { get; set; } = new();
    public OpeningList? Openings { get; set; }
    public Dictionary<string, int> Buried { get; set; } = new();
    /// <summary>Changes made to the model through the register in the period, the newest first, and how many in all.</summary>
    public List<ChangeRecord> History { get; set; } = new();
    public int HistoryTotal { get; set; }
}

public sealed class ReportTest
{
    public string Name { get; set; } = "";
    public DateTime? LastRun { get; set; }
    public int Open { get; set; }
    public Dictionary<string, int> BySeverity { get; set; } = new();
}

public sealed class ReportGroup
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string Test { get; set; } = "";
    public int Count { get; set; }
    public Severity Worst { get; set; }
    public string? Level { get; set; }
    public string? Assignee { get; set; }
    /// <summary>The models of the elements of the group: the model of the register first.</summary>
    public List<string> Models { get; set; } = new();
    /// <summary>The 3D view saved in the model for this group, when one was saved.</summary>
    public string? View { get; set; }
    /// <summary>A picture of the group in the model, JPEG, when one was asked for and could be taken.</summary>
    public byte[]? Picture { get; set; }
}

/// <summary>
/// Writes the report as one HTML page, in Italian, with its pictures inside: it opens in any
/// browser. The PDF is written by <see cref="ReportPdf"/>. Pure.
/// </summary>
public static class ReportWriter
{
    static readonly Severity[] Order = { Severity.Critical, Severity.Major, Severity.Minor, Severity.Negligible, Severity.Unclassified };

    public static string SeverityName(Severity s) => s switch
    {
        Severity.Critical => "Critica",
        Severity.Major => "Importante",
        Severity.Minor => "Lieve",
        Severity.Negligible => "Trascurabile",
        _ => "Da classificare",
    };

    internal static string FindingName(string kind) => kind switch
    {
        "crossing" => "Incroci troppo vicini",
        "parallel" => "Parallelismi troppo vicini",
        "cover" => "Profondità insufficiente",
        "slope" => "Pendenza insufficiente",
        "pull" => "Tratte troppo lunghe",
        "bends" => "Troppe curve tra pozzetti",
        _ => kind,
    };

    internal static string HostName(string kind) => kind switch
    {
        "structure" => "Strutture",
        "floor" => "Solai",
        "wall" => "Pareti",
        "roof" => "Coperture",
        _ => kind,
    };

    /// <summary>The model of an element: the model of the register when it is not in a linked one.</summary>
    internal static string ModelOf(ElementInfo e, string host) => e.Document.Length == 0 ? host : e.Document;

    /// <summary>The models of the two elements of a clash, once when they are the same.</summary>
    internal static string ModelsOf(Clash k, string host)
    {
        string a = ModelOf(k.A, host), b = ModelOf(k.B, host);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? a : a + " / " + b;
    }

    internal static bool TwoElements(Clash k) => k.B.Id != k.A.Id || k.B.Document != k.A.Document;

    internal static string? FindingText(Clash k) => k.Finding is null ? null :
        FindingName(k.Finding.Kind) + ": " + k.Finding.Measured.ToString("0.##", CultureInfo.InvariantCulture) + " " + k.Finding.Unit +
        ", richiesto " + k.Finding.Required.ToString("0.##", CultureInfo.InvariantCulture) + " " + k.Finding.Unit;

    internal const string Closing = "Preparato con Clash-MCP dal registro delle interferenze del modello. Lo strumento aiuta a ordinare e seguire le interferenze: non certifica che un modello ne sia privo.";

    static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    static string Day(DateTime d) => d.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    internal static int Count(Dictionary<string, int> by, Severity s) => by.GetValueOrDefault(s.ToString());

    public static string Html(ReportData d)
    {
        var h = new StringBuilder();
        h.Append("<!DOCTYPE html>\n<html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(d.Title)).Append("</title>\n<style>\n")
         .Append("body{font-family:Segoe UI,Arial,sans-serif;font-size:11pt;color:#1c1c1c;max-width:980px;margin:24px auto;padding:0 20px;line-height:1.4}\n")
         .Append("h1{font-size:20pt;margin:0 0 4px}h2{font-size:14pt;margin:28px 0 8px;border-bottom:2px solid #333;padding-bottom:3px}\n")
         .Append("table{border-collapse:collapse;width:100%;margin:8px 0}th,td{border:1px solid #bbb;padding:4px 8px;text-align:left;vertical-align:top}th{background:#eee}\n")
         .Append("td.n,th.n{text-align:right}.meta{color:#555}.sev-Critical{background:#f6c9c9}.sev-Major{background:#fde2c0}.sev-Minor{background:#fff6c4}\n")
         .Append(".tiles{display:flex;gap:10px;flex-wrap:wrap;margin:10px 0}.tile{border:1px solid #bbb;padding:8px 14px;min-width:110px}.tile b{display:block;font-size:18pt}\n")
         .Append("figure{margin:12px 0;page-break-inside:avoid}figure img{max-width:100%;border:1px solid #bbb}figcaption{color:#555;font-size:10pt}\n")
         .Append(".sign{margin-top:36px;color:#555;font-size:9pt}@media print{body{margin:0;max-width:none}h2{page-break-after:avoid}}\n")
         .Append("</style></head><body>\n");

        h.Append("<h1>").Append(E(d.Title)).Append("</h1>\n<p class=\"meta\">Modello di riferimento: <b>").Append(E(d.Model))
         .Append("</b> · ").Append(Day(d.At)).Append(" · preparato da ").Append(E(d.Author));
        if (d.Links.Count > 0) h.Append("<br>Modelli collegati coinvolti: ").Append(E(string.Join(", ", d.Links)));
        h.Append("</p>\n");

        // ---- the numbers
        h.Append("<h2>Situazione</h2>\n<div class=\"tiles\">");
        int open = d.Open.Values.Sum();
        h.Append("<div class=\"tile\"><b>").Append(open).Append("</b>interferenze aperte</div>");
        foreach (Severity s in Order)
            if (Count(d.Open, s) > 0)
                h.Append("<div class=\"tile sev-").Append(s).Append("\"><b>").Append(Count(d.Open, s)).Append("</b>").Append(E(SeverityName(s).ToLowerInvariant())).Append("</div>");
        if (d.Accepted > 0) h.Append("<div class=\"tile\"><b>").Append(d.Accepted).Append("</b>accettate</div>");
        h.Append("</div>\n");

        if (d.Changes is ChangeReport c)
        {
            h.Append("<p>Dal ").Append(Day(c.Since)).Append(": <b>").Append(c.New).Append("</b> nuove, <b>").Append(c.Resolved).Append("</b> risolte, <b>")
             .Append(c.Reopened).Append("</b> riaperte, <b>").Append(c.Accepted).Append("</b> accettate");
            if (c.OpenThen is int then) h.Append(". Aperte allora: ").Append(then).Append(", aperte ora: ").Append(c.OpenNow);
            h.Append(".</p>\n");
        }

        if (d.Tests.Count > 0)
        {
            h.Append("<table><tr><th>Controllo</th><th>Ultimo lancio</th><th class=\"n\">Aperte</th>");
            foreach (Severity s in Order) h.Append("<th class=\"n\">").Append(E(SeverityName(s))).Append("</th>");
            h.Append("</tr>\n");
            foreach (ReportTest t in d.Tests)
            {
                h.Append("<tr><td>").Append(E(t.Name)).Append("</td><td>").Append(t.LastRun is DateTime run ? Day(run) : "mai").Append("</td><td class=\"n\">").Append(t.Open).Append("</td>");
                foreach (Severity s in Order) h.Append("<td class=\"n\">").Append(Count(t.BySeverity, s) is int n && n > 0 ? n.ToString() : "").Append("</td>");
                h.Append("</tr>\n");
            }
            h.Append("</table>\n");
        }

        // ---- what to decide
        h.Append("<h2>Da decidere in riunione</h2>\n");
        if (d.Waiting.Count > 0)
        {
            h.Append("<p>Proposte in attesa di approvazione:</p><ul>");
            foreach (string w in d.Waiting) h.Append("<li>").Append(E(w)).Append("</li>");
            h.Append("</ul>\n");
        }
        if (d.ToDecide.Count == 0) h.Append("<p>Nessuna interferenza critica o importante aperta.</p>\n");
        else
        {
            h.Append("<table><tr><th>Gravità</th><th>Elementi (ID)</th><th>Modello</th><th>Livello</th><th>Controllo</th><th>Responsabile</th><th>Nota</th></tr>\n");
            foreach (Clash k in d.ToDecide)
            {
                h.Append("<tr class=\"sev-").Append(k.Severity).Append("\"><td>").Append(E(SeverityName(k.Severity))).Append("</td><td>")
                 .Append(E(k.A.Label()));
                if (TwoElements(k)) h.Append("<br>").Append(E(k.B.Label()));
                if (FindingText(k) is string finding) h.Append("<br><i>").Append(E(finding)).Append("</i>");
                h.Append("</td><td>").Append(E(ModelsOf(k, d.Model))).Append("</td><td>").Append(E(k.Level())).Append("</td><td>").Append(E(k.Test)).Append("</td><td>").Append(E(k.Assignee))
                 .Append("</td><td>").Append(E(k.Note)).Append("</td></tr>\n");
            }
            h.Append("</table>\n");
            if (d.ToDecideTotal > d.ToDecide.Count)
                h.Append("<p class=\"meta\">Sono le prime ").Append(d.ToDecide.Count).Append(" di ").Append(d.ToDecideTotal).Append(" tra critiche e importanti.</p>\n");
            foreach (Clash k in d.ToDecide.Where(k => d.Pictures.ContainsKey(k.Key)))
            {
                h.Append("<figure><img alt=\"\" src=\"data:image/jpeg;base64,").Append(Convert.ToBase64String(d.Pictures[k.Key])).Append("\"><figcaption>")
                 .Append(E(SeverityName(k.Severity))).Append(" · ").Append(E(k.A.Label()));
                if (TwoElements(k)) h.Append(" contro ").Append(E(k.B.Label()));
                h.Append(" · ").Append(E(ModelsOf(k, d.Model))).Append("</figcaption></figure>\n");
            }
        }

        // ---- groups, with pictures
        if (d.Groups.Count > 0)
        {
            h.Append("<h2>Gruppi principali</h2>\n<table><tr><th>Elemento (ID)</th><th>Controllo</th><th>Livello</th><th class=\"n\">Interferenze</th><th>Più grave</th><th>Responsabile</th><th>Modelli</th><th>Vista nel modello</th></tr>\n");
            foreach (ReportGroup g in d.Groups)
                h.Append("<tr class=\"sev-").Append(g.Worst).Append("\"><td>").Append(E(g.Label)).Append("</td><td>").Append(E(g.Test)).Append("</td><td>").Append(E(g.Level))
                 .Append("</td><td class=\"n\">").Append(g.Count).Append("</td><td>").Append(E(SeverityName(g.Worst))).Append("</td><td>").Append(E(g.Assignee))
                 .Append("</td><td>").Append(E(string.Join(", ", g.Models))).Append("</td><td>").Append(E(g.View)).Append("</td></tr>\n");
            h.Append("</table>\n");
            foreach (ReportGroup g in d.Groups.Where(g => g.Picture is not null))
                h.Append("<figure><img alt=\"\" src=\"data:image/jpeg;base64,").Append(Convert.ToBase64String(g.Picture!)).Append("\"><figcaption>")
                 .Append(E(g.Label)).Append(" · ").Append(g.Count).Append(" interferenze · ").Append(E(SeverityName(g.Worst).ToLowerInvariant())).Append("</figcaption></figure>\n");
        }

        // ---- changes made to the model
        if (d.History.Count > 0)
        {
            h.Append("<h2>Modifiche al modello</h2>\n<p>").Append(d.HistoryTotal).Append(" modifiche fatte con Clash-MCP nel periodo.</p>\n")
             .Append("<table><tr><th class=\"n\">N.</th><th>Data</th><th>Chi</th><th>Tipo</th><th>Cosa</th><th>Elementi (ID)</th></tr>\n");
            foreach (ChangeRecord r in d.History)
                h.Append("<tr><td class=\"n\">").Append(r.Number).Append("</td><td>").Append(Day(r.At)).Append("</td><td>").Append(E(r.By)).Append("</td><td>")
                 .Append(E(HistoryText.KindName(r.Kind))).Append(r.Undone ? " (annullata)" : "").Append("</td><td>").Append(E(r.Summary)).Append("</td><td>")
                 .Append(E(HistoryText.Ids(r.Changed.Concat(r.Created)))).Append("</td></tr>\n");
            h.Append("</table>\n");
            if (d.HistoryTotal > d.History.Count) h.Append("<p class=\"meta\">Sono le ultime ").Append(d.History.Count).Append(": lo storico completo si chiede a Claude.</p>\n");
        }

        // ---- openings
        if (d.Openings is { Total: > 0 } holes)
        {
            h.Append("<h2>Richiesta fori</h2>\n<p>").Append(holes.Total).Append(" attraversamenti in ").Append(holes.Hosts).Append(" elementi: ")
             .Append(string.Join(", ", holes.ByHostKind.Select(p => $"{E(HostName(p.Key).ToLowerInvariant())} {p.Value}"))).Append(".");
            int sealing = holes.Groups.Where(g => g.Host.FireRating is not null).Sum(g => g.Count);
            if (sealing > 0) h.Append(" Di questi, <b>").Append(sealing).Append("</b> attraversano elementi con resistenza al fuoco e vanno sigillati.");
            h.Append("</p>\n<table><tr><th>Elemento attraversato (ID)</th><th>Tipo</th><th>Livello</th><th>Resistenza al fuoco</th><th class=\"n\">Fori</th></tr>\n");
            foreach (OpeningGroup g in holes.Groups.Take(25))
                h.Append("<tr><td>").Append(E($"{g.Host.Category} {g.Host.Name} [{g.Host.Id}]")).Append("</td><td>").Append(E(HostName(g.HostKind))).Append("</td><td>")
                 .Append(E(g.Host.Level)).Append("</td><td>").Append(E(g.Host.FireRating)).Append("</td><td class=\"n\">").Append(g.Count).Append("</td></tr>\n");
            h.Append("</table>\n");
            if (holes.Groups.Count > 25) h.Append("<p class=\"meta\">Sono i primi 25 elementi di ").Append(holes.Groups.Count).Append(": l'elenco completo è nella tabella esportata.</p>\n");
        }

        // ---- buried networks
        if (d.Buried.Count > 0)
        {
            h.Append("<h2>Reti interrate</h2>\n<table><tr><th>Rilievo</th><th class=\"n\">Aperti</th></tr>\n");
            foreach ((string kind, int n) in d.Buried.OrderByDescending(p => p.Value))
                h.Append("<tr><td>").Append(E(FindingName(kind))).Append("</td><td class=\"n\">").Append(n).Append("</td></tr>\n");
            h.Append("</table>\n");
        }

        h.Append("<p class=\"sign\">").Append(E(Closing)).Append("</p>\n</body></html>\n");
        return h.ToString();
    }
}
