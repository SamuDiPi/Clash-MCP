using System.Text;
using Autodesk.Revit.UI;
using ClashMcp.Core;

namespace ClashMcp.Revit;

/// <summary>Asks the person at Revit, with a dialog, whenever something would lower the attention on a clash.</summary>
public sealed class RevitApprover : IApprover
{
    readonly RevitBridge _bridge;

    public RevitApprover(RevitBridge bridge, string userName)
    {
        _bridge = bridge;
        UserName = userName;
    }

    public string UserName { get; }

    public Decision ConfirmRule(Rule rule, RulePreview preview)
    {
        var text = new StringBuilder();
        text.AppendLine($"Gravità assegnata: {SeverityName(rule.Severity)}");
        text.AppendLine($"Proposta da: {rule.ProposedBy}");
        if (rule.Test is not null) text.AppendLine($"Solo per il test: {rule.Test}");
        text.AppendLine();
        text.AppendLine("Motivazione:");
        text.AppendLine(rule.Reason);
        text.AppendLine();
        text.AppendLine("Condizioni (devono valere tutte):");
        foreach (Condition c in rule.Conditions)
            text.AppendLine($"  • {SideName(c.Side)}{c.Field} {c.Op} {c.Value}".TrimEnd());
        text.AppendLine();
        text.AppendLine($"Interferenze aperte che la soddisfano: {preview.Matches}");
        text.AppendLine($"Prenderebbero questa gravità: {preview.WouldChange}");
        if (preview.Overridden > 0) text.AppendLine($"Restano con una regola più grave: {preview.Overridden}");
        return Ask($"Approvare la regola «{rule.Name}»?", text.ToString(),
            "Approva: da ora la applica il motore", "Respingi");
    }

    public Decision ConfirmRules(IReadOnlyList<(Rule Rule, RulePreview Preview)> rules)
    {
        var text = new StringBuilder();
        text.AppendLine("Le regole vengono approvate o respinte tutte insieme. Tra più regole che valgono per la stessa interferenza vince la più grave.");
        foreach ((Rule rule, RulePreview preview) in rules)
        {
            text.AppendLine();
            text.AppendLine($"{rule.Name}  →  {SeverityName(rule.Severity)}  ({preview.Matches} interferenze aperte)");
            text.AppendLine("  " + rule.Reason);
        }
        return Ask($"Approvare queste {rules.Count} regole?", text.ToString(), "Approva tutte: da ora le applica il motore", "Respingi tutte");
    }

    public Decision ConfirmAcceptance(IReadOnlyList<Clash> clashes, string? note)
    {
        var text = new StringBuilder();
        foreach (Clash c in clashes.Take(12))
            text.AppendLine($"  • {c.A.Label()} / {c.B.Label()}  ({SeverityName(c.Severity)})");
        if (clashes.Count > 12) text.AppendLine($"  … e altre {clashes.Count - 12}");
        if (!string.IsNullOrEmpty(note)) text.AppendLine().AppendLine("Nota: " + note);
        text.AppendLine().AppendLine("Un'interferenza accettata resta nel registro ma non viene più segnalata come da risolvere.");
        string title = clashes.Count == 1 ? "Accettare questa interferenza così com'è?" : $"Accettare queste {clashes.Count} interferenze così come sono?";
        return Ask(title, text.ToString(), "Accetta", "Non accettare");
    }

    public Decision ConfirmExclusion(GeometryExclusion exclusion, int openClashes)
    {
        var text = new StringBuilder();
        text.AppendLine(exclusion.Parameter is not null
            ? $"Solidi comandati dal parametro sì/no: {exclusion.Parameter}"
            : $"Solidi della sottocategoria: {exclusion.Subcategory}");
        text.AppendLine($"Categoria: {exclusion.Category ?? "tutte"}");
        text.AppendLine($"Proposta da: {exclusion.ProposedBy}");
        text.AppendLine();
        text.AppendLine("Motivazione:");
        text.AppendLine(exclusion.Reason);
        text.AppendLine();
        text.AppendLine("Questi solidi non verranno più controllati. Il corpo degli elementi resta controllato.");
        if (openClashes > 0) text.AppendLine($"Interferenze registrate su questa geometria, che verranno tolte: {openClashes}");
        return Ask("Escludere questa geometria dalla ricerca?", text.ToString(), "Escludi", "Respingi");
    }

    public Decision ConfirmBuriedSettings(BuriedSettings s)
    {
        static string Net(string n) => n.Trim() == "*" ? "tutte le reti" : "«" + n + "»";
        var text = new StringBuilder();
        text.AppendLine("Tratti interrati: " + string.Join(", ", s.Categories)
            + (string.IsNullOrWhiteSpace(s.FilterParameter) ? "" : $", solo dove «{s.FilterParameter}» contiene «{s.FilterContains}»")
            + (s.Level is null ? "" : $", livello {s.Level}"));
        text.AppendLine($"Le reti si distinguono dal parametro «{s.NetworkParameter}». Modelli collegati: {(s.IncludeLinks ? "sì" : "no")}.");
        text.AppendLine();
        text.AppendLine("DISTANZE TRA RETI" + (s.Distances.Count == 0 ? ": non controllate" : ""));
        foreach (NetworkDistance d in s.Distances)
            text.AppendLine($"  • {Net(d.A)} / {Net(d.B)}: incrocio {(d.CrossingMm is double c ? $"{c:0} mm" : "non controllato")}, parallelismo {(d.ParallelMm is double p ? $"{p:0} mm" : "non controllato")}");
        text.AppendLine("PROFONDITÀ MINIMA" + (s.MinCoverMm.Count == 0 ? ": non controllata" : s.Ground == "elevation" ? $", dal terreno a quota {s.GroundElevationMm:0} mm" : ", dal terreno modellato sopra il tubo"));
        foreach (NetworkLimit l in s.MinCoverMm) text.AppendLine($"  • {Net(l.Network)}: {l.Value:0} mm");
        text.AppendLine("PENDENZA MINIMA" + (s.MinSlopePercent.Count == 0 ? ": non controllata" : ""));
        foreach (NetworkLimit l in s.MinSlopePercent) text.AppendLine($"  • {Net(l.Network)}: {l.Value:0.##} %");
        text.AppendLine("TRATTE TRA POZZETTI" + (s.MaxPullLengthM is null && s.MaxBends is null ? ": non controllate" : ""));
        if (s.MaxPullLengthM is double m) text.AppendLine($"  • lunghezza massima: {m:0.#} m");
        if (s.MaxBends is int b) text.AppendLine($"  • curve al massimo: {b}");
        if (s.MaxPullLengthM is not null || s.MaxBends is not null) text.AppendLine($"  • pozzetti: famiglie con «{s.ChamberNameContains}» nel nome");
        text.AppendLine();
        text.AppendLine("Questi valori li hai dati tu: il programma non ne propone. Controlla che siano quelli del progetto.");
        return Ask("Salvare questi limiti per le reti interrate?", text.ToString(), "Salva", "Non salvare");
    }

    public Decision ConfirmBypass(BypassOutcome o)
    {
        string what = o.Kind == "conduit" ? "Tubo protettivo" : "Passerella";
        var text = new StringBuilder();
        text.AppendLine($"{what}: {o.Id}, lungo {o.LengthMm:0} mm");
        text.AppendLine($"Ostacolo: {o.Obstacle}");
        text.AppendLine();
        text.AppendLine($"Lascia il suo asse a {o.LeavesAtMm:0} mm dall'inizio e ci torna a {o.ReturnsAtMm:0} mm.");
        text.AppendLine($"Scostamento: {o.RiseMm:0} mm, rampe a {o.AngleDeg:0}°, tratto scostato lungo {o.TopLengthMm:0} mm ({o.MarginMm:0} mm prima e dopo l'ostacolo).");
        text.AppendLine("Vengono creati 4 tratti rettilinei e 4 raccordi nuovi.");
        text.AppendLine();
        text.AppendLine(o.ObstacleCleared ? "I nuovi tratti non toccano l'ostacolo." : "ATTENZIONE: i nuovi tratti toccano ancora l'ostacolo.");
        if (o.Hits.Count > 0)
        {
            text.AppendLine($"I nuovi tratti toccherebbero {o.Hits.Count} elementi:");
            foreach (ElementInfo hit in o.Hits.Take(8)) text.AppendLine($"  • {hit.Label()}");
        }
        text.AppendLine("I raccordi non fanno parte della prova.");
        text.AppendLine();
        text.AppendLine("I nuovi elementi prendono dal tratto a cui si agganciano:");
        text.AppendLine("  " + string.Join(", ", o.Parameters));
        if (o.Edit is { Shared: true } edit)
        {
            text.AppendLine();
            text.AppendLine("Modello condiviso" + (edit.Worksets.Count == 0 ? "." : $", workset: {string.Join(", ", edit.Worksets.Select(w => "«" + w + "»"))}."));
            text.AppendLine("Il tratto e quello che è collegato alla sua estremità vengono presi in prestito a tuo nome e restano tuoi fino alla prossima sincronizzazione.");
        }
        text.AppendLine();
        text.AppendLine("Lo scavallo si può annullare con Annulla di Revit, in un solo passo.");
        return Ask("Creare questo scavallo?", text.ToString(), "Crea", "Non creare");
    }

    public Decision ConfirmMove(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, MoveOutcome outcome)
    {
        bool many = elements.Count > 1;
        var text = new StringBuilder();
        text.AppendLine(many
            ? $"Elementi da spostare insieme: {elements.Count}"
            : $"Elemento: {elements[0].Id}");
        if (many)
            text.AppendLine("ID: " + string.Join(", ", elements.Take(20).Select(e => e.Id)) + (elements.Count > 20 ? $" e altri {elements.Count - 20}" : ""));
        if (outcome.Set is MoveSet set)
        {
            text.AppendLine($"  indicati: {set.Named.Count}, collegati: {set.Connected.Count}, fissati sopra: {set.Hosted.Count}, appoggiati: {set.Nearby.Count}");
            text.AppendLine("Si spostano tutti della stessa misura, come un corpo solo: pendenze e giunzioni tra loro restano come sono.");
        }
        text.AppendLine($"Spostamento: x {dxMm:0.#} mm, y {dyMm:0.#} mm, z {dzMm:0.#} mm");
        if (outcome.Set is { } pulled && (pulled.Stretched.Count > 0 || pulled.Strained.Count > 0))
        {
            text.AppendLine();
            if (pulled.Stretched.Count > 0)
                text.AppendLine($"Tratti che restano fermi e si allungano o accorciano, senza cambiare pendenza: {pulled.Stretched.Count}");
            if (pulled.Strained.Count > 0)
            {
                text.AppendLine($"ATTENZIONE: {pulled.Strained.Count} elementi restano fermi e hanno una giunzione con qualcosa che si sposta. Lì il collegamento viene tirato o si stacca:");
                text.AppendLine("  ID: " + string.Join(", ", pulled.Strained.Take(20)) + (pulled.Strained.Count > 20 ? $" e altri {pulled.Strained.Count - 20}" : ""));
            }
        }
        text.AppendLine();
        text.AppendLine($"Interferenze che spariscono: {outcome.Resolved.Count}");
        text.AppendLine($"Interferenze che restano: {outcome.Remaining}");
        text.AppendLine($"Interferenze nuove: {outcome.Created.Count}");
        foreach (RawClash c in outcome.Created.Take(8))
            text.AppendLine($"  • {c.A.Label()} / {c.B.Label()}");
        if (outcome.Edit is { Shared: true } edit)
        {
            text.AppendLine();
            text.AppendLine("Modello condiviso" + (edit.Worksets.Count == 0 ? "." : $", workset: {string.Join(", ", edit.Worksets.Select(w => "«" + w + "»"))}."));
            text.AppendLine(edit.AllBorrowedByMe
                ? (many ? "Gli elementi sono già in prestito a te." : "L'elemento è già in prestito a te.")
                : (many
                    ? "Spostandoli, gli elementi vengono presi in prestito a tuo nome dal modello centrale e restano tuoi fino alla prossima sincronizzazione."
                    : "Spostandolo, l'elemento viene preso in prestito a tuo nome dal modello centrale e resta tuo fino alla prossima sincronizzazione."));
            text.AppendLine("La prova è stata calcolata senza toccare il modello: gli elementi ospitati o collegati non nominati qui non sono stati considerati.");
        }
        text.AppendLine();
        text.AppendLine("Lo spostamento si può annullare con Annulla di Revit, in un solo passo.");
        return Ask(many ? $"Spostare questi {elements.Count} elementi?" : "Spostare questo elemento?", text.ToString(), "Sposta", "Non spostare");
    }

    /// <summary>Closing the dialog or pressing Cancel means "not now": nothing is decided.</summary>
    Decision Ask(string question, string details, string yes, string no) => _bridge.Run(_ =>
    {
        var dialog = new TaskDialog("Clash-MCP")
        {
            MainInstruction = question,
            MainContent = details,
            CommonButtons = TaskDialogCommonButtons.Cancel,
            DefaultButton = TaskDialogResult.Cancel,
            AllowCancellation = true,
        };
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, yes);
        dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, no);
        TaskDialogResult result = dialog.Show();
        return result == TaskDialogResult.CommandLink1 ? Decision.Approved
             : result == TaskDialogResult.CommandLink2 ? Decision.Rejected
             : Decision.Later;
    });

    static string SideName(string side) => side switch { "a" => "elemento A: ", "b" => "elemento B: ", _ => "" };

    public static string SeverityName(Severity severity) => severity switch
    {
        Severity.Critical => "critica",
        Severity.Major => "maggiore",
        Severity.Minor => "minore",
        Severity.Negligible => "trascurabile",
        _ => "non classificata",
    };
}
