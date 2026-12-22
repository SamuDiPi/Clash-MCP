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

    public Decision ConfirmMove(ElementRef element, double dxMm, double dyMm, double dzMm, MoveOutcome outcome)
    {
        var text = new StringBuilder();
        text.AppendLine($"Elemento: {element.Id}");
        text.AppendLine($"Spostamento: x {dxMm:0.#} mm, y {dyMm:0.#} mm, z {dzMm:0.#} mm");
        text.AppendLine();
        text.AppendLine($"Interferenze che spariscono: {outcome.Resolved.Count}");
        text.AppendLine($"Interferenze che restano: {outcome.Remaining}");
        text.AppendLine($"Interferenze nuove: {outcome.Created.Count}");
        foreach (RawClash c in outcome.Created.Take(8))
            text.AppendLine($"  • {c.A.Label()} / {c.B.Label()}");
        if (outcome.Edit is { Shared: true } edit)
        {
            text.AppendLine();
            text.AppendLine("Modello condiviso" + (edit.Workset is null ? "." : $", workset «{edit.Workset}»."));
            text.AppendLine(edit.BorrowedByMe
                ? "L'elemento è già in prestito a te."
                : "Spostandolo, l'elemento viene preso in prestito a tuo nome dal modello centrale e resta tuo fino alla prossima sincronizzazione.");
            text.AppendLine("La prova è stata calcolata senza toccare il modello: gli elementi ospitati o collegati non sono stati considerati.");
        }
        text.AppendLine();
        text.AppendLine("Lo spostamento si può annullare con Annulla di Revit.");
        return Ask("Spostare questo elemento?", text.ToString(), "Sposta", "Non spostare");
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
