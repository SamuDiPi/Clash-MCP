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
        string what = o.Kind switch { "conduit" => "Tubo protettivo", "pipe" => "Tubazione", "duct" => "Canale", _ => "Passerella" };
        var text = new StringBuilder();
        text.AppendLine(o.Pieces is { Count: > 1 } line
            ? $"{what}: {o.Id}, con altri {line.Count - 1} tratti in fila ({string.Join(", ", line)}), {o.LengthMm:0} mm in tutto"
            : $"{what}: {o.Id}, lungo {o.LengthMm:0} mm");
        text.AppendLine(o.MoreObstacles is { Count: > 0 } more
            ? $"Ostacoli: {o.Obstacle}, {string.Join(", ", more.Select(m => m.Id))} (uno scavallo solo per tutti)"
            : $"Ostacolo: {o.Obstacle}");
        if (o.Direction is string dir)
            text.AppendLine($"Passa {DirectionName(dir)} a {o.ClearanceMm:0} mm dagli ostacoli: lo scostamento è calcolato dal programma.");
        if (o.Alternatives is { Count: > 1 } tried)
            text.AppendLine("Direzioni provate: " + string.Join("; ", tried.Select(a => a.Error is null
                ? $"{DirectionName(a.Direction)} {a.RiseMm:0} mm, {(a.ObstacleCleared == true ? "supera" : "non supera")}, tocca {a.Hits}"
                : $"{DirectionName(a.Direction)} non possibile")));
        text.AppendLine();
        text.AppendLine($"Lascia il suo asse a {o.LeavesAtMm:0} mm dall'inizio e ci torna a {o.ReturnsAtMm:0} mm.");
        text.AppendLine($"Scostamento: {o.RiseMm:0} mm, rampe a {o.AngleDeg:0}°, tratto scostato lungo {o.TopLengthMm:0} mm ({o.MarginMm:0} mm prima e dopo l'ostacolo).");
        if (o.RequestedRiseMm is double asked)
            text.AppendLine($"Lo scostamento richiesto era {asked:0} mm: è stato portato a {o.RiseMm:0} mm perché tra le curve di ogni rampa resti un tratto dritto e lo scavallo resti unito.");
        text.AppendLine($"Vengono creati {o.NewSegments} tratti rettilinei e 4 raccordi nuovi.");
        if (o.Removed is { Count: > 0 } removed)
            text.AppendLine($"Vengono ELIMINATI {removed.Count} elementi tra i tratti in fila (giunti e tratti interi): {string.Join(", ", removed.Take(12))}");
        if (o.Lost is { Count: > 0 } lost)
            text.AppendLine($"ATTENZIONE: {lost.Count} elementi fissati su un tratto eliminato vengono eliminati con lui: {string.Join(", ", lost.Take(12))}");
        if (o.Carried is { Count: > 0 } carried)
            text.AppendLine($"Si spostano con il tratto scostato {carried.Count} elementi che ci stanno sopra: {string.Join(", ", carried.Take(12))}");
        if (o.ByHand is { Count: > 0 } byHand)
            text.AppendLine($"Restano dove sono {byHand.Count} elementi che stanno sulle rampe, da sistemare a mano: {string.Join(", ", byHand.Take(12))}");
        if (o.Kind is "pipe" or "duct")
            text.AppendLine("Isolamento e rivestimento non vengono rifatti sui nuovi tratti.");
        if (o.Network is not null)
        {
            text.AppendLine();
            text.AppendLine(o.CoverMm is double cover
                ? $"Tratto interrato, rete «{o.Network}»: il tratto scostato resta a {cover:0} mm sotto il terreno" +
                  (o.CoverRequiredMm is double required ? $", minimo impostato {required:0} mm." : ", nessun minimo impostato per questa rete.")
                : $"Tratto interrato, rete «{o.Network}»: la profondità del tratto scostato non si è potuta misurare.");
            if (o.CoverOk == false) text.AppendLine("ATTENZIONE: la profondità è sotto il minimo impostato.");
        }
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
            text.AppendLine("I tratti, quello che è collegato in fondo e gli elementi che si spostano vengono presi in prestito a tuo nome e restano tuoi fino alla prossima sincronizzazione.");
        }
        text.AppendLine();
        text.AppendLine("Lo scavallo si può annullare con Annulla di Revit, in un solo passo, oppure anche più tardi chiedendo a Claude di annullare l'ultima modifica: resta nello storico.");
        return Ask("Creare questo scavallo?", text.ToString(), "Crea", "Non creare");
    }

    static string DirectionName(string d) => d switch { "over" => "sopra", "under" => "sotto", "left" => "a sinistra", "right" => "a destra", _ => d };

    public Decision ConfirmParameter(ParameterOutcome o)
    {
        var text = new StringBuilder();
        text.AppendLine($"Parametro: {o.Name}");
        text.AppendLine($"Nuovo valore: {o.Value}");
        text.AppendLine();
        text.AppendLine($"Cambiano {o.Plan.ToChange.Count} elementi: {string.Join(", ", o.Plan.ToChange.Take(20))}{(o.Plan.ToChange.Count > 20 ? $" e altri {o.Plan.ToChange.Count - 20}" : "")}");
        foreach (string before in o.Plan.Before.Take(6)) text.AppendLine($"  ora {before}");
        if (o.Plan.Already.Count > 0) text.AppendLine($"Hanno già quel valore: {o.Plan.Already.Count}");
        if (o.Plan.Missing.Count > 0) text.AppendLine($"Non hanno il parametro: {o.Plan.Missing.Count}");
        if (o.Plan.ReadOnly.Count > 0) text.AppendLine($"Non lo lasciano scrivere: {o.Plan.ReadOnly.Count}");
        if (o.Plan.OnType.Count > 0) text.AppendLine($"Lo hanno nel tipo, e non vengono toccati: {o.Plan.OnType.Count}");
        if (o.Edit is { Shared: true })
            text.AppendLine("Gli elementi vengono presi in prestito a tuo nome e restano tuoi fino alla prossima sincronizzazione.");
        text.AppendLine();
        text.AppendLine("Il cambio si può annullare con Annulla di Revit, in un solo passo, oppure anche più tardi chiedendo a Claude di annullare l'ultima modifica: resta nello storico.");
        return Ask("Scrivere questo valore?", text.ToString(), "Scrivi", "Non scrivere");
    }

    public Decision ConfirmDeleteViews(IReadOnlyList<string> names)
    {
        var text = new StringBuilder();
        text.AppendLine($"Viste 3D di gruppi che non hanno più interferenze aperte: {names.Count}");
        text.AppendLine();
        foreach (string n in names.Take(20)) text.AppendLine("• " + n);
        if (names.Count > 20) text.AppendLine($"e altre {names.Count - 20}");
        text.AppendLine();
        text.AppendLine("La vista aperta sullo schermo e la vista Clash-MCP del registro non vengono toccate.");
        text.AppendLine("La cancellazione si può annullare con Annulla di Revit, in un solo passo.");
        return Ask("Cancellare queste viste?", text.ToString(), "Cancella le viste", "Lasciale");
    }

    public Decision ConfirmUndo(UndoOutcome o)
    {
        ChangeRecord c = o.Change!;
        var text = new StringBuilder();
        text.AppendLine($"Modifica {c.Number}: {HistoryText.KindName(c.Kind)}");
        text.AppendLine(c.Summary);
        text.AppendLine($"Fatta da {c.By} il {c.At.ToLocalTime():dd/MM/yyyy HH:mm}");
        text.AppendLine();
        text.AppendLine(c.Kind switch
        {
            "move" => "Gli elementi tornano dove erano.",
            "bypass" => $"I tratti e i raccordi dello scavallo vengono cancellati e l'elemento {c.Changed.FirstOrDefault()} torna dritto, unito come prima.",
            "replace" => "Gli elementi riprendono il tipo e la misura di prima.",
            "parameter" => "Gli elementi riprendono il valore di prima.",
            _ => "",
        });
        if (c.Changed.Count > 0) text.AppendLine($"Elementi: {HistoryText.Ids(c.Changed.Concat(c.Created))}");
        foreach (string w in o.Check?.Warnings ?? new()) text.AppendLine("• " + Plain(w));
        if (o.Edit is { Shared: true })
            text.AppendLine("Gli elementi vengono presi in prestito a tuo nome e restano tuoi fino alla prossima sincronizzazione.");
        text.AppendLine();
        text.AppendLine("Anche l'annullamento si può annullare con Annulla di Revit, in un solo passo.");
        return Ask("Annullare questa modifica?", text.ToString(), "Annulla la modifica", "Lascia com'è");
    }

    /// <summary>The notes of the check, in Italian, for the person at the model.</summary>
    static string Plain(string warning) => warning switch
    {
        _ when warning.StartsWith("The jump becomes") => "Lo scavallo torna un tratto dritto; se erano più pezzi in linea, torna un pezzo solo con i parametri del primo.",
        _ when warning.StartsWith("If the elements were changed") => "Se dopo questa modifica gli elementi sono stati cambiati a mano, controlla il risultato.",
        _ when warning.StartsWith("Some elements had no value") => "Alcuni elementi prima non avevano un valore: su quelli un numero non può tornare vuoto e resta com'è.",
        _ when warning.StartsWith("The old type") => "Un tipo di prima non c'è più nel modello: quell'elemento resta com'è.",
        _ => warning,
    };

    public Decision ConfirmParameterNames(StudioNames n)
    {
        var text = new StringBuilder();
        text.AppendLine("Nomi dei parametri dello studio, per tutti i modelli di questo computer:");
        text.AppendLine();
        text.AppendLine($"Impianto o rete: {n.System}");
        text.AppendLine($"Posa: {n.Laying}");
        text.AppendLine($"Resistenza al fuoco: {n.FireRating ?? "quella standard di Revit"}");
        text.AppendLine($"Da copiare sui raccordi delle passerelle: {(n.TrayParameters is null ? "elenco di partenza" : string.Join(", ", n.TrayParameters))}");
        text.AppendLine($"Da copiare sui raccordi dei tubi protettivi: {(n.ConduitParameters is null ? "elenco di partenza" : string.Join(", ", n.ConduitParameters))}");
        text.AppendLine();
        text.AppendLine("Le regole base sulla posa applicate da ora in poi useranno il nuovo nome; quelle già approvate restano come sono.");
        return Ask("Salvare questi nomi?", text.ToString(), "Salva", "Non salvare");
    }

    public Decision ConfirmReplace(ReplaceOutcome o)
    {
        var text = new StringBuilder();
        text.AppendLine($"Elementi da cambiare: {o.Count} ({o.Category})");
        text.AppendLine("ID: " + string.Join(", ", o.Elements.Take(20)) + (o.Elements.Count > 20 ? $" e altri {o.Elements.Count - 20}" : ""));
        foreach ((string type, int count) in o.FromTypes.Take(6)) text.AppendLine($"  ora: {type} ({count})");
        if (o.ToType is TypeInfo to) text.AppendLine($"Nuovo tipo: {to.Label()}{(o.NewFamily ? $" (categoria {to.Category})" : "")}");
        if (o.NewFamily)
            text.AppendLine("È di un'altra categoria: ogni elemento viene ELIMINATO e al suo posto ne viene posato uno nuovo, nello stesso punto e con la stessa rotazione. Gli elementi nuovi avranno ID nuovi.");
        if (o.DiameterMm is double d) text.AppendLine($"Nuovo diametro: {d:0} mm");
        if (o.WidthMm is double w) text.AppendLine($"Nuova larghezza: {w:0} mm");
        if (o.HeightMm is double h) text.AppendLine($"Nuova altezza: {h:0} mm");
        if (o.Fittings is { Count: > 0 } fittings) text.AppendLine($"Si adeguano anche {fittings.Count} raccordi collegati.");
        text.AppendLine();
        if (!o.Tried)
            text.AppendLine("La prova non ha cambiato il modello, che è condiviso: interferenze, parametri e collegamenti si vedranno dopo la sostituzione.");
        else
        {
            if (o.Resolved.Count > 0 || o.Created.Count > 0 || o.Remaining > 0)
                text.AppendLine($"Interferenze: {o.Resolved.Count} spariscono, {o.Created.Count} nuove, {o.Remaining} restano.");
            foreach (RawClash c in o.Created.Take(6)) text.AppendLine($"  • nuova: {c.A.Label()} / {c.B.Label()}");
            if (o.Lost is { Count: > 0 } lost)
            {
                text.AppendLine($"ATTENZIONE: il nuovo tipo non ha {lost.Count} parametri compilati, che si perdono:");
                foreach (string p in lost.Take(8)) text.AppendLine($"  • {p}");
            }
            if (o.Reconnect is { Count: > 0 } again)
                text.AppendLine($"Da ricollegare a mano: {string.Join(", ", again.Take(12))}");
            if (o.Disconnected is { Count: > 0 } off)
                text.AppendLine($"ATTENZIONE: si staccano i collegamenti di {off.Count} elementi: {string.Join(", ", off.Take(12))}");
        }
        text.AppendLine("Workset e parametri che il nuovo tipo ha vengono mantenuti.");
        if (o.Edit is { Shared: true })
            text.AppendLine("Gli elementi vengono presi in prestito a tuo nome e restano tuoi fino alla prossima sincronizzazione.");
        text.AppendLine();
        text.AppendLine("La sostituzione si può annullare con Annulla di Revit, in un solo passo, oppure anche più tardi chiedendo a Claude di annullare l'ultima modifica: resta nello storico.");
        return Ask("Sostituire questi elementi?", text.ToString(), "Sostituisci", "Non sostituire");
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
        text.AppendLine("Lo spostamento si può annullare con Annulla di Revit, in un solo passo, oppure anche più tardi chiedendo a Claude di annullare l'ultima modifica: resta nello storico.");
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
