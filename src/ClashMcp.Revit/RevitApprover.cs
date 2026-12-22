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
