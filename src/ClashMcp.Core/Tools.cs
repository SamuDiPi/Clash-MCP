using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClashMcp.Core;

public sealed record ToolDef(string Name, string Description, JsonObject Schema, Func<ClashService, JsonElement, object?> Run)
{
    /// <summary>Short name for the person who sees the tool in the assistant's interface.</summary>
    public string Title { get; init; } = "";
    public ToolKind Kind { get; init; } = ToolKind.Write;
    /// <summary>For tools that can tell how far they are: called instead of Run, with (done, total) or null.</summary>
    public Func<ClashService, JsonElement, Action<int, int>?, object?>? Tracked { get; init; }
}

/// <summary>
/// What a tool does to the register and the model, so that an assistant's interface can let
/// reading go and ask before the rest. Read: changes nothing. Write: adds or updates.
/// Destructive: deletes something or changes the model.
/// </summary>
public enum ToolKind { Read, Write, Destructive }

/// <summary>A tool result that comes with a picture.</summary>
public sealed record Pictured(object? Value, ViewImage Image);

/// <summary>
/// The tools an assistant can call. The MCP server publishes this list and forwards each call
/// over the pipe; the add-in runs it here against the register. One table for both sides.
/// </summary>
public static class Tools
{
    public static object? Call(ClashService service, string name, JsonElement args, Action<int, int>? progress = null)
    {
        ToolDef tool = All.FirstOrDefault(t => t.Name == name) ?? throw new KeyNotFoundException($"Unknown tool '{name}'.");
        return tool.Tracked is not null ? tool.Tracked(service, args, progress) : tool.Run(service, args);
    }

    /// <summary>Title and kind of every tool, in one place so that none is forgotten.</summary>
    static readonly Dictionary<string, (string Title, ToolKind Kind)> Meta = new()
    {
        ["what_can_you_do"] = ("Cosa so fare", ToolKind.Read),
        ["what_next"] = ("Da dove comincio", ToolKind.Read),
        ["whats_new"] = ("Cosa c'è di nuovo", ToolKind.Read),
        ["model_info"] = ("Stato del modello", ToolKind.Read),
        ["list_tests"] = ("Elenco dei test", ToolKind.Read),
        ["save_test"] = ("Salva un test", ToolKind.Write),
        ["delete_test"] = ("Elimina un test", ToolKind.Destructive),
        ["run_test"] = ("Lancia un test", ToolKind.Write),
        ["cancel_run"] = ("Ferma il test in corso", ToolKind.Write),
        ["run_status"] = ("Avanzamento del test", ToolKind.Read),
        ["list_runs"] = ("Storico dei lanci", ToolKind.Read),
        ["changes_since"] = ("Cosa è cambiato", ToolKind.Read),
        ["list_groups"] = ("Interferenze per gruppi", ToolKind.Read),
        ["list_clashes"] = ("Elenco delle interferenze", ToolKind.Read),
        ["get_clash"] = ("Dettaglio di un'interferenza", ToolKind.Read),
        ["get_element"] = ("Dati di un elemento", ToolKind.Read),
        ["show_clash"] = ("Mostra nel modello", ToolKind.Write),
        ["update_clashes"] = ("Nota, responsabile o accettazione", ToolKind.Write),
        ["list_rules"] = ("Elenco delle regole", ToolKind.Read),
        ["propose_rule"] = ("Proponi una regola", ToolKind.Write),
        ["preview_rule"] = ("Anteprima di una regola", ToolKind.Read),
        ["request_rule_approval"] = ("Chiedi l'approvazione di una regola", ToolKind.Write),
        ["withdraw_rule"] = ("Ritira una regola proposta", ToolKind.Destructive),
        ["list_base_rules"] = ("Regole base per la progettazione integrata", ToolKind.Read),
        ["apply_base_rules"] = ("Applica le regole base", ToolKind.Write),
        ["try_move"] = ("Prova uno spostamento", ToolKind.Read),
        ["apply_move"] = ("Sposta un elemento", ToolKind.Destructive),
        ["try_bypass"] = ("Prova uno scavallo", ToolKind.Read),
        ["apply_bypass"] = ("Crea uno scavallo", ToolKind.Destructive),
        ["list_types"] = ("Tipi disponibili", ToolKind.Read),
        ["try_set_parameter"] = ("Prova a cambiare un parametro", ToolKind.Read),
        ["apply_set_parameter"] = ("Cambia un parametro", ToolKind.Destructive),
        ["get_parameter_names"] = ("Nomi dei parametri dello studio", ToolKind.Read),
        ["set_parameter_names"] = ("Imposta i nomi dei parametri", ToolKind.Write),
        ["report_problem"] = ("Segnala un problema", ToolKind.Write),
        ["try_replace"] = ("Prova una sostituzione", ToolKind.Read),
        ["apply_replace"] = ("Sostituisci elementi", ToolKind.Destructive),
        ["get_buried_settings"] = ("Limiti per le reti interrate", ToolKind.Read),
        ["set_buried_settings"] = ("Imposta i limiti per le reti interrate", ToolKind.Write),
        ["check_buried"] = ("Controlla le reti interrate", ToolKind.Read),
        ["list_openings"] = ("Richiesta fori", ToolKind.Read),
        ["export_openings"] = ("Esporta la richiesta fori", ToolKind.Write),
        ["list_geometry_parts"] = ("Parti della geometria", ToolKind.Read),
        ["list_exclusions"] = ("Elenco delle esclusioni", ToolKind.Read),
        ["propose_exclusion"] = ("Proponi un'esclusione", ToolKind.Write),
        ["request_exclusion_approval"] = ("Chiedi l'approvazione di un'esclusione", ToolKind.Write),
        ["withdraw_exclusion"] = ("Ritira un'esclusione proposta", ToolKind.Destructive),
        ["export_bcf"] = ("Esporta in BCF", ToolKind.Write),
        ["export_csv"] = ("Esporta in tabella", ToolKind.Write),
        ["export_report"] = ("Verbale di coordinamento", ToolKind.Write),
        ["color_view"] = ("Colora la vista delle interferenze", ToolKind.Write),
        ["save_group_views"] = ("Salva una vista per gruppo", ToolKind.Write),
        ["list_history"] = ("Storico delle modifiche", ToolKind.Read),
        ["list_sessions"] = ("Revit aperti", ToolKind.Read),
        ["choose_session"] = ("Scegli il Revit su cui lavorare", ToolKind.Write),
        ["list_old_views"] = ("Viste dei gruppi risolti", ToolKind.Read),
        ["delete_old_views"] = ("Cancella le viste dei gruppi risolti", ToolKind.Destructive),
        ["try_undo"] = ("Prova ad annullare l'ultima modifica", ToolKind.Read),
        ["apply_undo"] = ("Annulla l'ultima modifica", ToolKind.Destructive),
    };

    static ToolDef Describe(ToolDef tool) =>
        Meta.TryGetValue(tool.Name, out (string Title, ToolKind Kind) meta)
            ? tool with { Title = meta.Title, Kind = meta.Kind }
            : throw new InvalidOperationException($"Tool '{tool.Name}' has no title and kind.");

    /// <summary>Tools made only of fixed text, which the server answers itself, even with no Revit open.</summary>
    public static readonly IReadOnlySet<string> Local = new HashSet<string> { "what_can_you_do", "whats_new" };

    // Declared after Meta: static fields are filled in the order they are written.
    public static readonly IReadOnlyList<ToolDef> All = Build().Select(Describe).ToList();

    static List<ToolDef> Build()
    {
        JsonObject filter = Props(
            ("test", Str("Only clashes of this test.")),
            ("status", StrList("Any of New, Active, Resolved, Approved. Default: everything except Resolved.")),
            ("severity", StrList("Any of Critical, Major, Minor, Negligible, Unclassified. Unclassified means no approved rule covers the clash.")),
            ("group", Str("Only clashes of this group (the key from list_groups by element).")),
            ("level", Str("Only clashes on this level.")),
            ("rule", Str("Only clashes classified by this rule id.")));

        JsonObject condition = new()
        {
            ["type"] = "object",
            ["properties"] = Props(
                ("side", Str("a, b or any (default). Conditions on a and b must hold for the two different elements, in either order.")),
                ("field", Str("category, categoryCode (language-independent, prefer it), name, level, system, workset (workshared models only), sizeMm, document, part (param:<name> or subcategory of the clashing solid, missing for the body), param:<parameter name> for an element; volumeCm3, verified, clashLevel, relation for the clash.")),
                ("op", Str("eq, neq, contains, in (values separated by ;), lt, lte, gt, gte, exists, missing. Missing data satisfies only 'missing'.")),
                ("value", Str("The value to compare with. Not needed for exists and missing."))),
            ["required"] = new JsonArray("field", "op"),
        };

        return new List<ToolDef>
        {
            new("what_can_you_do",
                "What this connector can do, in Italian, grouped by area: for each thing a sentence the user can say to get it and, when there is one, the name of the ready-made request that does it; then what it does not do. It needs no open model. " +
                "Call it whenever the user asks what you can do, what the tool or connector is for, or what it is able to do. Answer from it in plain Italian, one short line per area with one or two sentences to say, then the limits; do not name tools. " +
                "If the user rather asks where to start on their model, call what_next instead.",
                Schema(new JsonObject()),
                (s, a) => new { abilities = Capabilities.All, limits = Capabilities.Limits }),

            new("whats_new",
                "What is new in the installed version of Clash-MCP, in Italian, from its list of changes; with since, every version after that one up to the installed one. It needs no open model. " +
                "Call it when the user asks what is new, what changed, what the update brought or what to try after updating. If they say which version they had, pass it as since. " +
                "Answer in plain Italian: the version and its points, briefly, then offer to try one of them on the open model; do not name tools.",
                Schema(Props(("since", Str("The version the user had before, like 0.8.0-beta.1. Leave out for the installed version only.")))),
                (s, a) => Changelog.WhatsNew(a.Str("since"))),

            new("what_next",
                "What is worth doing now on the open model, most useful first, read from the state of its register: each step has the reason, the name of the ready-made request that does it, and a sentence the user can say. Call it when the user does not say what they want, greets you, asks what they can do or where to start, and after finishing a task, then offer the steps in plain words in the user's language. The texts are written for the user: pass them on, do not show tool names.",
                Schema(new JsonObject()),
                (s, a) => new { steps = s.NextSteps() }),

            new("model_info",
                "The open model: title, levels, linked models, categories with element counts, and the state of its clash register. Start here.",
                Schema(new JsonObject()),
                (s, a) => s.ModelStatus()),

            new("list_tests", "The saved interference tests of the open model.", Schema(new JsonObject()),
                (s, a) => s.ListTests()),

            new("save_test",
                "Creates or replaces a saved test: every element of categoriesA is checked against every element of categoriesB. Categories can be given by name or by the language-independent code from model_info. Keep tests narrow (one pair of disciplines, one level): a whole building in one test is slow and blocks the modelling program while it runs.",
                Schema(Props(
                    ("name", Str("Name of the test.")),
                    ("categoriesA", StrList("Category names as model_info lists them.")),
                    ("categoriesB", StrList("Category names as model_info lists them.")),
                    ("level", Str("Limits the test to one level. Omit for all levels.")),
                    ("minVolumeCm3", Num("Tolerance: overlaps smaller than this are ignored as contact noise. Default 1.")),
                    ("includeLinks", Bool("Also check elements of linked models. Default true.")),
                    ("kind", Str("hard (default): solids of A against solids of B. clearance: the free space in front of each element of A, as deep as clearanceMm, against the solids of B; use it for panels and equipment that must stay reachable.")),
                    ("clearanceMm", Num("For kind=clearance: depth of the free space in front of the elements of A, in millimetres. Ask the user for the value their rules require; do not assume one.")),
                    ("clearanceFaces", StrList("For kind=clearance: on which sides the free space must stay: front (default), back, sides, above, below. Use front for panels to open, front and sides for machines to service.")),
                    ("includeRelated", Bool("Also record elements that overlap by construction: connected (pipe and fitting) or hosted (device and its ceiling). Default false.")),
                    ("phase", Str("Which elements exist for the test. Omit it: what the views of the project show (their phase and phase filter), so elements demolished earlier or of a later phase are not checked. '*': every element whatever its phase. Or the name of a phase.")),
                    ("phaseFilter", Str("Name of a phase filter. Omit it: the one the views use."))),
                    "name", "categoriesA", "categoriesB"),
                (s, a) => s.SaveTest(new TestDefinition
                {
                    Name = a.Str("name") ?? "",
                    CategoriesA = a.List("categoriesA"),
                    CategoriesB = a.List("categoriesB"),
                    Level = a.Str("level"),
                    MinVolumeCm3 = a.Number("minVolumeCm3") ?? 1.0,
                    IncludeLinks = a.Flag("includeLinks") ?? true,
                    Kind = a.Str("kind") ?? "hard",
                    ClearanceMm = a.Number("clearanceMm"),
                    ClearanceFaces = a.List("clearanceFaces") is { Count: > 0 } faces ? faces : null,
                    IncludeRelated = a.Flag("includeRelated") ?? false,
                    Phase = a.Str("phase"),
                    PhaseFilter = a.Str("phaseFilter"),
                })),

            new("delete_test", "Deletes a saved test and the clashes it recorded.",
                Schema(Props(("name", Str("Name of the test."))), "name"),
                (s, a) => new { deletedClashes = s.DeleteTest(a.Str("name") ?? "") }),

            new("run_test",
                "Runs a saved test and updates the register: clashes found again keep their state and notes, clashes no longer found become Resolved, resolved ones that come back are reopened. If the search is still going after the wait, the answer has running=true: call run_status until it ends.",
                Schema(Props(
                    ("name", Str("Name of the test.")),
                    ("waitSeconds", Num("How long to wait for the result. Default 40.")),
                    ("onlyChanged", Bool("Check again only the elements changed since the last full run of this test in this session. Much faster after a small edit; the answer has partial=true when it was possible, otherwise everything is checked."))),
                    "name"),
                (s, a) => s.RunTest(a.Str("name") ?? "", a.Number("waitSeconds") ?? 40, a.Flag("onlyChanged") ?? false))
            {
                Tracked = (s, a, progress) => s.RunTest(a.Str("name") ?? "", a.Number("waitSeconds") ?? 40, a.Flag("onlyChanged") ?? false, progress),
            },

            new("cancel_run", "Stops the test that is running. The register stays as it was before the run.",
                Schema(new JsonObject()),
                (s, a) => new { stopping = s.CancelRun() }),

            new("run_status", "Progress or result of the test started with run_test.",
                Schema(Props(("waitSeconds", Num("How long to wait for the result. Default 40.")))),
                (s, a) => s.RunStatus(a.Number("waitSeconds") ?? 40))
            {
                Tracked = (s, a, progress) => s.RunStatus(a.Number("waitSeconds") ?? 40, progress),
            },

            new("list_runs",
                "The runs recorded for the model, latest first: when, how many clashes found, new, reopened, resolved, and how many stayed open. Use it to show how the model is going over time.",
                Schema(Props(("test", Str("Only the runs of this test.")), ("limit", Num("How many, default 20.")))),
                (s, a) => s.ListRuns(a.Str("test"), (int)(a.Number("limit") ?? 20))),

            new("changes_since",
                "What changed in the register from a date on: clashes that appeared, were resolved, came back after being resolved, were accepted, with totals per pair of categories and the open count then and now. Use it for 'what changed since Monday' and to prepare a coordination meeting. The register only knows what the runs saw: run the tests first if the model was edited since.",
                Schema(Props(
                    ("since", Str("Start of the period, as a date or date and time like 2026-12-14 or 2026-12-14T09:00 (local time). Omit for the last session: one day before the latest run.")),
                    ("test", Str("Only this test.")))),
                (s, a) => s.ChangesSince(ParseDate(a.Str("since")), a.Str("test"))),

            new("list_groups",
                "Clashes grouped, most severe first. Use it before list_clashes: a thousand clashes are usually a few dozen problems. by=element puts each clash under the element that clashes the most (one pipe through forty joists is one group).",
                Schema(With(filter, ("by", Str("element (default), system, workset (workshared models: usually one per discipline), level, rule, severity or categories.")))),
                (s, a) => s.Groups(Filter(a), a.Str("by") ?? "element")),

            new("list_clashes",
                "Clashes of the register in compact form, most severe first, in pages. Each has a stable key, state, severity, the rule that set it, and for both elements the id the modelling program knows them by. When you report a clash to the user always give both element ids: they use them to find the elements in the model.",
                Schema(With(filter, ("offset", Num("First row, from 0.")), ("limit", Num("Rows per page, default 50, at most 200.")))),
                (s, a) =>
                {
                    List<Clash> all = s.Query(Filter(a));
                    int offset = Math.Max(0, (int)(a.Number("offset") ?? 0));
                    int limit = Math.Clamp((int)(a.Number("limit") ?? 50), 1, 200);
                    return new { total = all.Count, offset, clashes = all.Skip(offset).Take(limit).Select(Brief).ToList() };
                }),

            new("get_clash", "One clash in full, with the parameters recorded for both elements.",
                Schema(Props(("key", Str("Key of the clash."))), "key"),
                (s, a) => s.GetClash(a.Str("key") ?? "")),

            new("get_element", "Current data of one element read from the model, with all its parameters.",
                Schema(Props(("id", Num("Element id.")), ("document", Str("Name of the linked model. Omit for the host model."))), "id"),
                (s, a) => s.GetElement(new ElementRef(a.Str("document") ?? "", (long)(a.Number("id") ?? 0)))),

            new("show_clash",
                "Selects the elements of the given clashes, or of a whole group, and frames them in a 3D view of the modelling program so the user can look at them. With image=true the answer also carries a picture of that view, with the clashing elements outlined in red: look at it before judging a clash you are not sure about, and when the user asks to see it in the conversation.",
                Schema(Props(
                    ("keys", StrList("Keys of the clashes to show.")),
                    ("group", Str("Or: a group key, to show all its open clashes.")),
                    ("sectionBox", Bool("Cut the view around the elements. Default true. A picture is taken only of a cut view.")),
                    ("image", Bool("Also return a picture of the view. Default false.")))),
                (s, a) =>
                {
                    bool wanted = a.Flag("image") ?? false;
                    (int shown, ViewImage? picture) = s.Show(a.List("keys"), a.Str("group"), a.Flag("sectionBox") ?? true, wanted);
                    if (picture is null) return new { elementsShown = shown, image = wanted ? "not available" : null };
                    if (picture.Data.Length > MaxImageBytes) return new { elementsShown = shown, image = "too large to send" };
                    return new Pictured(new { elementsShown = shown }, picture);
                }),

            new("update_clashes",
                "Sets note or assignee on clashes, or changes their state. Setting status=Approved (the clash is accepted as it is) opens a confirmation for the user in the modelling program and applies only if they agree; status=Active reopens an accepted clash.",
                Schema(Props(
                    ("keys", StrList("Keys of the clashes.")),
                    ("status", Str("Approved or Active.")),
                    ("note", Str("Note to record. Empty string clears it.")),
                    ("assignee", Str("Who must fix it. Empty string clears it."))),
                    "keys"),
                (s, a) =>
                {
                    ClashStatus? status = a.Str("status") is string text ? ParseEnum<ClashStatus>(text) : null;
                    (int changed, Decision? decision) = s.UpdateClashes(a.List("keys"), status, a.Str("note"), a.Str("assignee"));
                    return new { changed, userDecision = decision?.ToString() };
                }),

            new("list_rules", "The classification rules of the model: approved (applied by the engine), proposed (waiting for the user) and rejected, each with its reason and author.",
                Schema(new JsonObject()),
                (s, a) => s.ListRules()),

            new("propose_rule",
                "Proposes a rule that gives a severity to every clash matching its conditions. A proposal changes nothing: it is recorded with its reason and returned with a preview of what it would affect. Propose a rule when several unclassified clashes share a cause the user would judge the same way; state the engineering reason, because the user approves the reason, not the syntax. When several approved rules match a clash, the most severe wins.",
                Schema(Props(
                    ("name", Str("Short name of the rule.")),
                    ("reason", Str("Why these clashes deserve this severity. Mandatory.")),
                    ("severity", Str("Critical, Major, Minor or Negligible.")),
                    ("conditions", new JsonObject { ["type"] = "array", ["items"] = condition, ["description"] = "All must hold." }),
                    ("test", Str("Limits the rule to one test. Omit to apply it to all."))),
                    "name", "reason", "severity", "conditions"),
                (s, a) =>
                {
                    var rule = new Rule
                    {
                        Name = a.Str("name") ?? "",
                        Reason = a.Str("reason") ?? "",
                        Severity = ParseEnum<Severity>(a.Str("severity") ?? ""),
                        Test = a.Str("test"),
                        Conditions = a.TryGetProperty("conditions", out JsonElement list) && list.ValueKind == JsonValueKind.Array
                            ? list.EnumerateArray().Select(c => new Condition
                            {
                                Side = (c.Str("side") ?? "any").ToLowerInvariant(),
                                Field = c.Str("field") ?? "",
                                Op = (c.Str("op") ?? "").ToLowerInvariant(),
                                Value = c.Str("value"),
                            }).ToList()
                            : new List<Condition>(),
                    };
                    (Rule saved, RulePreview preview) = s.ProposeRule(rule, "assistant");
                    return new { rule = saved, preview };
                }),

            new("preview_rule", "What a rule would affect now: how many open clashes match, how many would take its severity, how many keep a more severe rule.",
                Schema(Props(("id", Str("Rule id, like R3."))), "id"),
                (s, a) =>
                {
                    (Rule rule, RulePreview preview) = s.PreviewRule(a.Str("id") ?? "");
                    return new { rule, preview };
                }),

            new("request_rule_approval",
                "Shows a proposed rule to the user in the modelling program, with its reason and preview, and waits for their answer. Only an approved rule is applied. Call it after explaining the rule to the user in the conversation.",
                Schema(Props(("id", Str("Rule id, like R3."))), "id"),
                (s, a) =>
                {
                    (Rule rule, Decision decision, RulePreview preview) = s.RequestRuleApproval(a.Str("id") ?? "");
                    return new { userDecision = decision.ToString(), rule, preview };
                }),

            new("withdraw_rule", "Removes a rule that is still a proposal or was rejected. Approved rules can be retired only by the user.",
                Schema(Props(("id", Str("Rule id, like R3."))), "id"),
                (s, a) => { s.WithdrawRule(a.Str("id") ?? ""); return new { withdrawn = true }; }),

            new("list_base_rules",
                "The ready-made rules for integrated design, where electrical, mechanical, fire protection and building models meet, and the tests worth having between the disciplines. The rules come in groups: contacts that are there by construction (a lamp in a ceiling, a socket in a wall, a conduit laid in a chase, connected elements) become Negligible, so they stop looking like clashes; soft contacts (insulation, flexible ducts, electrical against electrical) become Minor; crossings of structure, floors and walls become Critical or Major; and installations against each other become Major with a reason that says who usually gives way. " +
                "Each rule comes with its state in the register (null when it is not there) and how many open clashes it matches now. The most severe rule that matches a clash wins. Use it at the first check of a model, before classifying by hand: show the groups to the user, say what each does, and apply the ones they want with apply_base_rules. " +
                "'tests' are suggestions: create the ones the user wants with the ordinary tool for tests. B05 and B06 look for 'tracc' and 'incass' in the parameter Posa: if the office writes the laying differently, propose an ordinary rule with their wording instead. B30 looks for 'scaric' in the system name.",
                Schema(Props()),
                (s, a) => new { rules = s.ListBaseRules(), tests = BaseRules.Tests }),

            new("apply_base_rules",
                "Puts base rules in the register and asks the user, once for all of them, to approve them in the modelling program. Give the codes (B01, B02, ...), or none for all the rules not approved yet. They take effect only if the user agrees; then the open clashes are classified again and the answer says how many changed. Tell the user first which rules you are about to ask for and what each does.",
                Schema(Props(("codes", StrList("Codes of the base rules. Empty: all.")))),
                (s, a) => s.ApplyBaseRules(a.List("codes"), "assistant")),

            new("try_move",
                "What would happen to the clashes of some elements, in a test, if they were moved together by the same distance: which open clashes disappear, which stay, which new ones appear. Nothing changes in the model. Use it before suggesting a fix, so that you only suggest moves that do not create other clashes. " +
                "Everything moves as one rigid body, so slopes and the way pieces are joined are kept. A piece moved alone clashes with its own neighbours and bends what is joined to it: use 'follow' to take along what belongs with it. follow=connected is the usual choice: it goes through tees and other junctions, takes what is fixed on the moved elements (a junction box on a cable tray) and what is joined to that (the conduits leaving the box, even when they are not fixed on the tray), and stops at equipment and at straight pieces that run in the direction of the move, which take it up by getting longer or shorter without changing slope. follow=context also takes pieces that merely sit on a moved element. follow=run stops at the next junction. " +
                "The answer has 'moved' (all the ids) and 'set': named, connected, hosted, nearby, then 'stretched' (pieces that stay and change length) and 'strained' (elements that stay although a moved piece is joined to them and cannot take the move up: there the joint is pulled or comes apart). Tell the user how many elements move and why, and name the strained ones by id: they must be looked at. If there are many strained ones, the move is the wrong fix. " +
                "Distances are in millimetres along the model axes (z is up). In a workshared model the trial is computed on a copy of the geometry, so nothing is borrowed from the central model, and the answer has 'edit': the worksets, the elements other people hold (held) and those the central model has newer (outOfDate). If someone else holds one, say who instead of proposing the move.",
                Schema(MoveProps(), "test"),
                (s, a) => s.TryMove(a.Str("test") ?? "", MoveElements(a), a.Number("dxMm") ?? 0, a.Number("dyMm") ?? 0, a.Number("dzMm") ?? 0, a.Str("follow") ?? "none")),

            new("apply_move",
                "Moves some elements of the host model together, as one change the user can undo in one step. Use the same elements and the same 'follow' as the try_move that showed the move helps. The user sees in the modelling program how many elements move and why, what the move does to the clashes and where it pulls on what stays, and it is applied only if they agree. Tell them first what you propose, with the ids. Run the test again afterwards with onlyChanged. In a workshared model the elements are borrowed from the central model in the user's name and stay so until they synchronise: tell them. The call is refused, without asking the user, when another person holds one of the elements or the central model has a newer version of one.",
                Schema(MoveProps(), "test"),
                (s, a) => s.ApplyMove(a.Str("test") ?? "", MoveElements(a), a.Number("dxMm") ?? 0, a.Number("dyMm") ?? 0, a.Number("dzMm") ?? 0, a.Str("follow") ?? "none")),

            new("try_bypass",
                "What would happen if a straight cable tray or conduit jumped over (or under, or round) an obstacle instead of being moved whole: the piece is cut before and after the obstacle, the part between is rebuilt aside by the given offset, and two ramps with four fittings join it to what stays. Use it when moving the whole run is too much, or creates other clashes. Nothing changes in the model. " +
                "Give the id of the straight piece, the id of the obstacle, and the offset of the raised part from the axis of the piece: dzMm to go over (positive) or under (negative), dxMm/dyMm to go round. 'angle' is the angle of the ramps (15 to 90, default 45; 90 is a square step) and 'marginMm' how far before and after the obstacle the raised part runs (default 100). " +
                "Prefer direction to an offset: direction=over, under, left or right with clearanceMm (the distance to keep from the obstacles, asked to the user) works out the least offset by itself from the obstacles, the size of the piece and its fittings; direction=auto tries all four and picks the one that clears the obstacles touching the least ('alternatives' lists them): tell the user which one and why. " +
                "Several obstacles close together in the same stretch (two beams in a row) go in moreObstacles: one jump gets past all of them instead of two jumps one after the other. " +
                "It also works on a straight pipe or duct: their insulation is not rebuilt, say so. When the jump does not fit in the piece, the pieces that go on in the same line are taken in ('pieces'), and the couplings and whole pieces between them are deleted ('removed'). 'carried' are the boxes and devices fixed on or sitting on the raised part, which move with it; 'byHand' those on the ramps, to place by hand; 'lost' those fixed on a deleted piece, which the modelling program deletes with it: tell the user all three before applying. For a buried piece, coverMm is the depth of the raised part below the ground and coverRequiredMm the least the saved buried settings ask: when coverOk is false say so, and never suggest a depth yourself. " +
                "The jump always stays joined: before laying it out the fittings of this type and size are measured, and when the offset asked for is less than the least that leaves a straight piece between the two fittings of each ramp, it is raised to that least (riseMm, with requestedRiseMm set and minRiseMm the least): tell the user. The same for the margin when the two fittings of the raised part would not fit. This least is what the fittings need, not a rule of the project. " +
                "The answer says where the piece leaves its line and where it is back on it (leavesAtMm, returnsAtMm, from the start of the piece), whether the obstacle is cleared, and what the new straight pieces would touch (hits): try another offset or angle until hits is empty. The fittings are not part of the trial. 'parameters' lists what the new pieces and fittings take from the piece: the workset and the parameters the office uses to tell installations apart. The call is refused when the jump does not fit in the piece: then use a steeper angle, a smaller margin, or move the run.",
                Schema(BypassProps(), "test", "id", "obstacleId"),
                (s, a) => s.TryBypass(a.Str("test") ?? "", (long)(a.Number("id") ?? 0), new ElementRef(a.Str("obstacleDocument") ?? "", (long)(a.Number("obstacleId") ?? 0)),
                                      a.Number("dxMm") ?? 0, a.Number("dyMm") ?? 0, a.Number("dzMm") ?? 0, a.Number("marginMm"), a.Number("angle"),
                                      MoreObstacles(a), a.Str("direction"), a.Number("clearanceMm"))),

            new("apply_bypass",
                "Builds the jump shown by try_bypass, with the same values, as one change the user can undo in one step: new straight pieces and new fittings are created. Every new element takes the workset and the listed parameters of the tray or conduit it is joined to. The user sees the jump in the modelling program and it is built only if they agree: tell them first what you propose, with the ids and the measures. The answer has 'built': the ids of the new pieces and fittings, the parameters copied, and 'notCopied' (name → id) where a new element does not have a parameter or does not let write it: report those, they must be filled by hand. Run the test again afterwards. In a workshared model the piece and what is joined to its far end are borrowed in the user's name.",
                Schema(BypassProps(), "test", "id", "obstacleId"),
                (s, a) => s.ApplyBypass(a.Str("test") ?? "", (long)(a.Number("id") ?? 0), new ElementRef(a.Str("obstacleDocument") ?? "", (long)(a.Number("obstacleId") ?? 0)),
                                        a.Number("dxMm") ?? 0, a.Number("dyMm") ?? 0, a.Number("dzMm") ?? 0, a.Number("marginMm"), a.Number("angle"),
                                        MoreObstacles(a), a.Str("direction"), a.Number("clearanceMm"))),

            new("list_types",
                "The types loaded in the open model for one category (by name or code, e.g. Electrical Fixtures or OST_GenericModel; see describe_model), each with its family, its name, its id and how many elements have it. Use it before try_replace to find the type to change into: the user picks it, you never choose a type or a size for them on design grounds.",
                Schema(Props(
                    ("category", Str("Category of the types.")),
                    ("nameContains", Str("Only the types whose family or type name contains this text, e.g. pozzett.")),
                    ("limit", Num("How many types to list. Default 80."))), "category"),
                (s, a) =>
                {
                    List<TypeInfo> all = s.ListTypes(a.Str("category") ?? "", a.Str("nameContains"));
                    int limit = (int)(a.Number("limit") ?? 80);
                    return new { total = all.Count, types = all.Take(limit) };
                }),

            new("try_replace",
                "What would happen if elements took another type (for example chambers, boxes, light fittings or trays of another family or type: always within one category) or another size (straight trays, conduits, pipes and ducts; their fittings follow). Nothing changes in the model. " +
                "A type of another category is allowed for family instances that are not hosted on a wall or a face (newFamily=true): each element is deleted and a new one is placed at the same point with the same turn, workset and parameters, and joints are made again where the new family has a connector at the same point; 'reconnect' lists those to join by hand. The new elements get new ids, so their clashes in the register will show as resolved and new at the next run: say so. " +
                "Give the elements as ids, or as sameTypeAs (the id of one element: all those of its type) with an optional level; then typeId (from list_types) and/or widthMm, heightMm or diameterMm. The type and the size are the user's choice: ask, never pick them yourself. " +
                "With 'test' the answer says which of their clashes in that test would go (resolved) and which would appear (created). 'lost' are parameters with a value that the new type does not have; 'disconnected' are elements whose joints would break: tell the user both. " +
                "When 'tried' is false (in a workshared model, so that nothing is borrowed) clashes, parameters and joints were not measured: say so. Ids of every element you name.",
                Schema(ReplaceProps()),
                (s, a) => s.TryReplace(Replacement(a), a.Str("test"))),

            new("apply_replace",
                "Makes the change shown by try_replace, with the same values, as one change the user can undo in one step. The user sees it in the modelling program and it is done only if they agree. Parameters that the change empties but the new type has are written back with their old value, the workset too. Report what was changed, what was not and why, and the parameters lost, with ids.",
                Schema(ReplaceProps()),
                (s, a) => s.ApplyReplace(Replacement(a), a.Str("test"))),

            new("try_set_parameter",
                "What writing one value on a parameter of many elements would do, for example Posa = interrata on all the conduits of a stretch: which elements would change, which already have that value, which do not have the parameter, where it is read-only, where it belongs to the type (not changed: that would change every element of the type), and some values now. Nothing changes in the model. " +
                "The value is text as the modelling program shows it: a text, sì/no for yes/no, a number with its unit for lengths. The value is the user's: ask, never pick it on design grounds. Name the elements with their ids.",
                Schema(SelectionProps(("name", Str("Name of the parameter, as in the properties.")), ("value", Str("The value to write."))), "name", "value"),
                (s, a) => s.TrySetParameter(ParameterRequest(a))),

            new("apply_set_parameter",
                "Writes the value shown by try_set_parameter, with the same values, as one change the user can undo in one step. The user sees it in the modelling program and it is written only if they agree. Report what changed and what not, with ids.",
                Schema(SelectionProps(("name", Str("Name of the parameter.")), ("value", Str("The value to write."))), "name", "value"),
                (s, a) => s.ApplySetParameter(ParameterRequest(a))),

            new("get_parameter_names",
                "How the studio calls its own parameters on this computer: system (the installation or network, default Impianto), laying (how a piece is laid, default Posa), fireRating (the parameter of the fire rating; null = the standard one), trayParameters and conduitParameters (what a jump copies onto new fittings; null = the usual list). Use these names wherever you look for a parameter by name, for example networkParameter and filterParameter of the buried settings.",
                Schema(Props()),
                (s, a) => s.GetParameterNames()),

            new("set_parameter_names",
                "Saves how the studio calls its parameters, for every model on this computer. It replaces the saved names: read them first and send the whole object. The user sees them in the modelling program and they are saved only if they agree. Ask the user for the exact names as they appear in the properties; never guess them.",
                Schema(Props(
                    ("system", Str("Parameter of the installation or network.")),
                    ("laying", Str("Parameter of the laying.")),
                    ("fireRating", Str("Parameter of the fire rating; leave out for the standard one.")),
                    ("trayParameters", StrList("Parameters a new piece or fitting takes from a cable tray; leave out for the usual list.")),
                    ("conduitParameters", StrList("The same for conduits."))), "system", "laying"),
                (s, a) =>
                {
                    (StudioNames names, string decision, bool saved) = s.SetParameterNames(new StudioNames
                    {
                        System = a.Str("system") ?? "", Laying = a.Str("laying") ?? "", FireRating = a.Str("fireRating"),
                        TrayParameters = a.List("trayParameters") is { Count: > 0 } tray ? tray : null,
                        ConduitParameters = a.List("conduitParameters") is { Count: > 0 } conduit ? conduit : null,
                    });
                    return new { names, userDecision = decision, saved };
                }),

            new("report_problem",
                "Prepares a report of a problem for the person who follows the tool: version, model, what the user was doing, what they expected, what happened, the ids involved, the operation asked, and the last lines of the diary (operations and errors, no data of the elements). It is saved as a text file next to the register and returned as text. " +
                "Use it when the user says something did not work or came out wrong: ask what they did and saw if it is not clear, put the ids you know, then show them the text ready to paste in the chat with their colleagues, and tell them to look it over before sending, since it holds the name of the model.",
                Schema(Props(
                    ("what", Str("What the user was doing, in their words.")),
                    ("expected", Str("What they expected.")),
                    ("happened", Str("What happened instead, including any error message.")),
                    ("ids", StrList("Ids of the elements involved.")),
                    ("request", Str("The operation that was asked, with its values, e.g. apply_bypass id 123 obstacle 456 dzMm 300."))), "what"),
                (s, a) =>
                {
                    (string path, string text) = s.ReportProblem(a.Str("what") ?? "", a.Str("expected"), a.Str("happened"), MoveElements(a).Select(e => e.Id).ToList(), a.Str("request"));
                    return new { path, text };
                }),

            new("get_buried_settings",
                "The limits saved for the check of buried networks (conduits and pipes in the ground), or null when none is saved yet. Buried networks are not checked on overlaps but on distances: between networks where they cross and where they run side by side, depth below the ground, slope, and stretches of conduit between chambers.",
                Schema(Props()),
                (s, a) => new { settings = s.GetBuriedSettings() }),

            new("set_buried_settings",
                "Saves the limits for the check of buried networks. It replaces the saved ones: read them first and send the whole object. The user sees the values in the modelling program and they are saved only if they agree. " +
                "Never propose a value for a distance, a depth, a slope or a length: they come from the rules of the project, so ask the user for each, and leave out the ones they do not give: that check is then skipped and said so. " +
                "settings: categories (names or codes of the buried straight pieces, e.g. OST_Conduit, OST_PipeCurves; see describe_model), filterParameter + filterContains (optional: only pieces whose parameter contains a text, e.g. Posa / interr), level (optional), includeLinks (default true), " +
                "networkParameter (the parameter that tells the networks apart, default Impianto; without a value the system name or the category is used), " +
                "distances: list of { a, b, crossingMm, parallelMm } with network names or * for any, free distance between the outsides of the pieces; " +
                "minCoverMm: list of { network, value }, depth of the top of the piece below the ground; ground: surface (the terrain or floor modelled above, default) or elevation with groundElevationMm; groundCategories (optional); " +
                "minSlopePercent: list of { network, value } for the networks that flow by gravity; " +
                "maxPullLengthM and maxBends: longest stretch of conduit and most bends between two chambers; chamberNameContains (default pozzett): chambers are the families whose name contains it.",
                Schema(Props(("settings", new JsonObject { ["type"] = "object", ["description"] = "The whole settings object, as described." })), "settings"),
                (s, a) =>
                {
                    if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty("settings", out JsonElement given) || given.ValueKind != JsonValueKind.Object)
                        throw new ArgumentException("Give 'settings' as an object.");
                    BuriedSettings settings = given.Deserialize<BuriedSettings>(Json.Options) ?? new BuriedSettings();
                    (BuriedSettings saved, string decision, bool done) = s.SetBuriedSettings(settings);
                    return new { saved = done, userDecision = decision, settings = saved };
                }),

            new("check_buried",
                "Checks the buried networks against the saved limits and lists what is out of them, the worst first. Nothing changes in the model. Kinds of finding: crossing (two networks too close where they cross or come near), parallel (too close while running side by side, with lengthM: for how long), cover (top of the piece too shallow below the ground), slope (too flat), pull (stretch of conduit between two chambers too long), bends (too many bends between two chambers). " +
                "Each finding has the ids of the elements, their network, the measured and the required value with the unit, and where it is. The findings are filed in the clash register under the test 'interrati', each with its 'key': use the ordinary tools on them to show them in the model, add a note, assign them, accept them, export them to BCF or to a table, and write rules on them with the field 'finding' (the kind). A finding that is no longer found is closed by itself. 'new' marks what was not there at the check before; the answer also says how many are gone and how many came back. 'skipped' lists the checks not made because their limit is not set: ask the user for it instead of guessing. Read 'warnings': they say what could not be measured. " +
                "Distances are measured between straight pieces, from their axes and outside sizes: fittings are not measured. A clash of a buried piece with foundations or walls is an ordinary test: define one between the buried categories and the structural ones.",
                Schema(Props(
                    ("kind", Str("Only this kind of finding: crossing, parallel, cover, slope, pull or bends.")),
                    ("limit", Num("How many findings to list. Default 50.")))),
                (s, a) => s.CheckBuried(a.Str("kind"), (int)(a.Number("limit") ?? 50))),

            new("list_openings",
                "The request for openings: every open clash where a line of an installation (duct, pipe, cable tray, conduit) goes through a structural element, a slab, a wall or a roof is a hole someone has to agree to. They are grouped by the element crossed, structure first, each with what goes through it, its outside size, where it is (metres) and the key of the clash. Contacts by construction (severity Negligible) and resolved clashes are left out; accepted crossings are kept, because they still need their hole. " +
                "marginMm is the room to leave around each installation: the size of the hole is the size of the installation plus the margin on each side. Never propose it: ask the user, and without it give only the sizes of the installations. Read 'notes'. Where the element crossed has a fire rating (host.fireRating) the crossing has to be sealed: 'sealings' counts them, name them to the user. Nothing is drawn in the model: this is a list to send to the structural engineer and the architect.",
                Schema(Props(
                    ("test", Str("Only the crossings found by this test. Omit for all.")),
                    ("marginMm", Num("Room to leave around each installation, in millimetres. Ask the user.")),
                    ("mergeWithinMm", Num("Holes of the same element whose centres are closer than this become one slot ('slots', with estimated sizes). Ask the user; without it nothing is merged.")),
                    ("limit", Num("How many crossed elements to list. Default 50.")))),
                (s, a) =>
                {
                    OpeningList list = s.ListOpenings(a.Str("test"), a.Number("marginMm"), a.Number("mergeWithinMm"));
                    list.Groups = list.Groups.Take(Math.Clamp((int)(a.Number("limit") ?? 50), 1, 500)).ToList();
                    return list;
                }),

            new("export_openings", "Exports the request for openings as a table (CSV, semicolon separated), one row per hole, in the clash-export folder next to the register.",
                Schema(Props(
                    ("fileName", Str("File name without folder.")),
                    ("test", Str("Only the crossings found by this test. Omit for all.")),
                    ("marginMm", Num("Room to leave around each installation, in millimetres. Ask the user.")),
                    ("mergeWithinMm", Num("Merge the holes of the same element closer than this into slots. Ask the user."))), "fileName"),
                (s, a) =>
                {
                    (string path, int rows) = s.ExportOpenings(a.Str("fileName") ?? "", a.Str("test"), a.Number("marginMm"), a.Number("mergeWithinMm"));
                    return new { path, rows };
                }),

            new("list_geometry_parts",
                "The parts of the geometry of the elements of the given categories: the body, the solids of each subcategory, and the solids that a yes/no family parameter shows and hides (with how many elements have it on). Each comes with element count, average volume and the exclusion that names it. Use it when clashes look unreal: families often contain geometry that is not a physical object (coverage radius of a detector, clearance or maintenance zone, light cone), usually switched by a yes/no parameter. A part much larger than the body of its elements is a strong hint. Solids switched off and light sources are never checked.",
                Schema(Props(("categories", StrList("Category names as model_info lists them."))), "categories"),
                (s, a) => s.DescribeGeometry(a.List("categories"))),

            new("list_exclusions", "The geometry exclusions of the model: approved (left out of every search), proposed and rejected, each with its reason.",
                Schema(new JsonObject()),
                (s, a) => s.ListExclusions()),

            new("propose_exclusion",
                "Proposes to leave some solids out of the clash search because they are not a physical object: either the solids switched by a yes/no parameter (left out even where the parameter is on) or those of a subcategory. Give one of the two. The body of the elements is still checked. A proposal changes nothing until the user approves it with request_exclusion_approval. Do not propose it for geometry that is physical but unimportant: that is what rules are for.",
                Schema(Props(
                    ("parameter", Str("Name of the yes/no parameter as list_geometry_parts gives it.")),
                    ("subcategory", Str("Or: subcategory name as list_geometry_parts gives it.")),
                    ("category", Str("Category of the elements. Omit to apply to every category.")),
                    ("reason", Str("Why this geometry is not a physical object. Mandatory."))),
                    "reason"),
                (s, a) => s.ProposeExclusion(a.Str("category"), a.Str("subcategory"), a.Str("parameter"), a.Str("reason") ?? "", "assistant")),

            new("request_exclusion_approval",
                "Shows a proposed exclusion to the user in the modelling program and waits for their answer. On approval the open clashes recorded on that geometry are removed from the register; run the tests again afterwards.",
                Schema(Props(("id", Str("Exclusion id, like X2."))), "id"),
                (s, a) =>
                {
                    (GeometryExclusion exclusion, Decision decision, int removed) = s.RequestExclusionApproval(a.Str("id") ?? "");
                    return new { userDecision = decision.ToString(), exclusion, removedClashes = removed };
                }),

            new("withdraw_exclusion", "Removes an exclusion that is still a proposal or was rejected. Approved exclusions can be retired only by the user.",
                Schema(Props(("id", Str("Exclusion id, like X2."))), "id"),
                (s, a) => { s.WithdrawExclusion(a.Str("id") ?? ""); return new { withdrawn = true }; }),

            new("export_bcf",
                "Exports the filtered clashes as a BCF 2.1 file to send to other designers. The file goes in the clash-export folder next to the register.",
                Schema(With(filter,
                    ("fileName", Str("File name without folder.")),
                    ("perGroup", Bool("One issue per group instead of one per clash. Default true.")),
                    ("snapshots", Bool($"Put a picture of the model in each issue. The view of the modelling program moves once per issue, so it is slow and limited to {ClashService.MaxSnapshots} issues. Default false."))), "fileName"),
                (s, a) =>
                {
                    bool wanted = a.Flag("snapshots") ?? false;
                    (string path, int topics, int snapshots) = s.ExportBcf(a.Str("fileName") ?? "", Filter(a), a.Flag("perGroup") ?? true, wanted);
                    return new { path, topics, snapshots = wanted ? snapshots : (int?)null };
                }),

            new("export_csv", "Exports the filtered clashes as a table (CSV, semicolon separated) in the clash-export folder next to the register.",
                Schema(With(filter, ("fileName", Str("File name without folder."))), "fileName"),
                (s, a) =>
                {
                    (string path, int rows) = s.ExportCsv(a.Str("fileName") ?? "", Filter(a));
                    return new { path, rows };
                }),

            new("export_report",
                $"Writes the report for a coordination meeting in the clash-export folder next to the register, as PDF (default) or as one HTML page: the model of reference and the linked models involved, open clashes by severity and by test, what changed since a date, the proposals waiting for an answer, the critical and major clashes to decide on with their ids and the model of each element, the main groups, the request for openings and the findings on buried networks. With snapshots=true each clash to decide on gets a short picture (the first {ClashService.MaxClashPictures}) and the main groups get one too, at most {ClashService.MaxReportPictures} pictures in all: the view of the model moves once per picture, so it takes a while. With saveViews=true a 3D view is saved in the model for each main group and its name goes in the report. The report is in Italian. Tell the user where the file is.",
                Schema(Props(
                    ("fileName", Str("File name without folder.")),
                    ("title", Str("Title of the report. Default: Verbale di coordinamento.")),
                    ("since", Str("Start of the period for 'what changed', e.g. 2026-12-14. Default: the last working session.")),
                    ("snapshots", Bool("Put a short picture of the clashes to decide on and of the main groups. Default false.")),
                    ("format", Str("pdf or html. Default pdf.")),
                    ("saveViews", Bool("Also save a 3D view in the model for each main group, named as in the report. Default false."))), "fileName"),
                (s, a) =>
                {
                    (string path, int groups, int pictures, int views) = s.ExportReport(a.Str("fileName") ?? "", a.Str("title"), ParseDate(a.Str("since")),
                        a.Flag("snapshots") ?? false, a.Str("format") ?? "pdf", a.Flag("saveViews") ?? false);
                    return new { path, groups, pictures, views };
                }),

            new("color_view",
                "Colours the elements of the open clashes in the 3D view of the register (the view named Clash-MCP), by the worst severity of their clashes (critical red, major orange, minor yellow, negligible grey, not classified purple) or by status (new red, active orange, accepted green). The colours are put again after each run of a test, until by=none takes them away. Only the look of that view changes, not the model, so no confirmation is asked. Elements of linked models cannot be coloured one by one: the answer counts them, tell the user.",
                Schema(Props(
                    ("by", Str("severity, status, or none to take the colours away.")),
                    ("test", Str("Only the clashes of this test. Default: all tests."))), "by"),
                (s, a) =>
                {
                    (ColorResult r, string by, string? test) = s.ColorView(a.Str("by") ?? "", a.Str("test"));
                    return new
                    {
                        view = r.View, by, test, colored = r.Colored, linked = r.Linked, missing = r.Missing, cleared = r.Cleared,
                        legend = by == "severity"
                            ? Enum.GetValues<Severity>().Reverse().Select(v => new { value = v.ToString(), color = Palette.Name(v) }).ToArray()
                            : by == "status"
                                ? new[] { ClashStatus.New, ClashStatus.Active, ClashStatus.Approved }.Select(v => new { value = v.ToString(), color = Palette.Name(v) }).ToArray()
                                : null,
                        renewedAfterEachRun = by != "none",
                    };
                }),

            new("list_sessions",
                "The Revit sessions open on this computer with Clash-MCP, each with its number, the model it has open and whether requests go to it. With one open, every request goes to it; with more, the user must say which, then call choose_session.",
                Schema(Props()),
                (s, a) => Sessions.List().Select((x, i) => new { number = i + 1, model = x.Model, revit = x.Revit, user = x.User, started = x.Started }).ToList()),

            new("choose_session",
                "Chooses the Revit that receives the requests from now on, when several are open: by its number in list_sessions or by the name of its model. Only when the user said which.",
                Schema(Props(("which", Str("The number in list_sessions, or the name (or part of it) of the model."))), "which"),
                (s, a) => throw new InvalidOperationException("This is answered by the connector, not by Revit: update Clash-MCP if you see this.")),

            new("list_old_views",
                "The 3D views saved for groups (named 'Clash-MCP - ...') whose group has no open clash any more, so they can go. Nothing changes.",
                Schema(Props()),
                (s, a) => new { views = s.OldViews(), note = "Only views whose name starts with 'Clash-MCP - ' are considered; the view Clash-MCP of the register and views renamed by hand are never touched." }),

            new("delete_old_views",
                "Deletes the 3D views of groups that have no open clash any more, after the person at the model agrees in the Revit dialog. Without names, all those of list_old_views; with names, only those of them. The view open on screen is not deleted.",
                Schema(Props(("names", StrList("Names of the views to delete, from list_old_views. Default: all of them.")))),
                (s, a) =>
                {
                    (List<string> asked, string decision, List<string> deleted) = s.DeleteOldViews(a.List("names"));
                    return new { asked, userDecision = decision, deleted, kept = asked.Except(deleted).ToList() };
                }),

            new("list_history",
                "The changes made to the model through the register, the newest first: number, kind (move, bypass, replace, parameter, undo), what was done, who and when, the ids changed, made and deleted, whether it was undone and whether it can be. Changes made by hand in Revit are not in it.",
                Schema(Props(
                    ("since", Str("Only changes from this date, e.g. 2026-12-14.")),
                    ("kind", Str("Only this kind: move, bypass, replace, parameter or undo.")),
                    ("element", Num("Only changes that touched this element id.")),
                    ("limit", Num("How many, default 50.")))),
                (s, a) => s.ListHistory(ParseDate(a.Str("since")), a.Str("kind"), a.Number("element") is double e ? (long)e : null, (int)(a.Number("limit") ?? 50))
                           .Select(r => new
                           {
                               number = r.Number, kind = r.Kind, summary = r.Summary, by = r.By, at = r.At,
                               changed = r.Changed, created = r.Created.Count > 0 ? r.Created : null, deleted = r.Deleted.Count > 0 ? r.Deleted : null,
                               undone = r.Undone ? true : (bool?)null, undoneBy = r.UndoneBy, undoneAt = r.UndoneAt, undoOf = r.UndoOf,
                               canUndo = r.Kind != "undo" && !r.Undone && r.Undo is not null,
                           }).ToList()),

            new("try_undo",
                "What undoing a change made through the register would do: which change it is, whether its elements are still there, what to look at. Nothing changes. Without a number, the last change not yet undone. With a number, an older change can be undone too, as long as no later change still in place touched the same elements: otherwise the answer names those changes.",
                Schema(Props(("number", Num("The number of the change, from list_history. Default: the last one.")))),
                (s, a) => UndoShape(s.TryUndo(a.Number("number") is double n ? (int)n : null))),

            new("apply_undo",
                "Undoes a change made through the register, after the person at the model agrees in the Revit dialog: a move goes back, a jump becomes a straight piece again, a replaced element gets its old type and size, a parameter its old value. The undo is written in the history. Without a number, the last change; with a number, an older one, if no later change still in place touched the same elements. Tell the user what was undone and what to check.",
                Schema(Props(("number", Num("The number of the change, from list_history or try_undo. Default: the last one.")))),
                (s, a) => UndoShape(s.ApplyUndo(a.Number("number") is double n ? (int)n : null))),

            new("save_group_views",
                "Saves a 3D view in the model for each main group of open clashes (not negligible, the worst first, then the largest): the same groups and the same names as the report, like 'Clash-MCP - Tubazioni ... (12345)'. Each view is cut around the elements of its group and takes the phase and the phase filter of the project. A view with the same name is updated; views are never deleted, also when their group is solved: tell the user they can delete those by hand.",
                Schema(Props(
                    ("test", Str("Only the groups of this test. Default: all tests.")),
                    ("max", Num("How many groups, 1 to 50. Default 15.")))),
                (s, a) => s.SaveGroupViews(a.Str("test"), (int)(a.Number("max") ?? 15))
                           .Select(v => new { name = v.View.Name, outcome = v.View.Outcome, test = v.Test, group = v.Group, clashes = v.Clashes }).ToList()),
        };
    }

    // ---- shapes ----------------------------------------------------------

    static object UndoShape(UndoOutcome o) => new
    {
        change = o.Change is ChangeRecord c ? new { number = c.Number, kind = c.Kind, summary = c.Summary, by = c.By, at = c.At } : null,
        refused = o.Refused,
        missing = o.Check?.Missing.Count > 0 ? o.Check.Missing : null,
        warnings = o.Check?.Warnings.Count > 0 ? o.Check.Warnings : null,
        edit = o.Edit,
        applied = o.Applied,
        userDecision = o.UserDecision,
        done = o.Done,
        record = o.Record,
    };

    static object Brief(Clash c) => new
    {
        key = c.Key,
        test = c.Test,
        status = c.Status.ToString(),
        severity = c.Severity.ToString(),
        rule = c.RuleId,
        group = c.Group,
        level = c.Level(),
        volumeCm3 = Math.Round(c.VolumeCm3, 1),
        notVerified = c.Verified ? (bool?)null : true,
        relation = c.Relation,
        a = Brief(c.A),
        b = Brief(c.B),
        note = c.Note,
        assignee = c.Assignee,
    };

    static object Brief(ElementInfo e) => new
    {
        id = e.Id,
        category = e.Category,
        categoryCode = e.CategoryCode,
        name = e.Name,
        system = e.System,
        workset = e.Workset,
        sizeMm = e.SizeMm,
        part = e.Part,
        document = e.Document.Length == 0 ? null : e.Document,
    };

    static ClashFilter Filter(JsonElement a) => new()
    {
        Test = a.Str("test"),
        Statuses = a.List("status").Select(ParseEnum<ClashStatus>).ToList(),
        Severities = a.List("severity").Select(ParseEnum<Severity>).ToList(),
        Group = a.Str("group"),
        Level = a.Str("level"),
        Rule = a.Str("rule"),
    };

    static JsonObject MoveProps() => Props(
        ("test", Str("Name of the test to check against.")),
        ("ids", new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" }, ["description"] = "Ids of the elements to move together. They must be in the host model." }),
        ("id", Num("Id of a single element to move. Same as ids with one entry.")),
        ("follow", Str("What moves along with the named elements: none (default), run, connected or context. See the description.")),
        ("dxMm", Num("Move along x.")), ("dyMm", Num("Move along y.")), ("dzMm", Num("Move along z.")));

    static JsonObject ReplaceProps() => Props(
        ("ids", StrList("Ids of the elements to change, in the host model.")),
        ("sameTypeAs", Num("Instead of ids: the id of one element; all the elements of its type are changed.")),
        ("level", Str("With sameTypeAs: only those on this level.")),
        ("typeId", Num("Id of the new type, from list_types.")),
        ("widthMm", Num("New width of straight trays or rectangular ducts.")),
        ("heightMm", Num("New height of straight trays or rectangular ducts.")),
        ("diameterMm", Num("New diameter of conduits, pipes or round ducts.")),
        ("test", Str("Optional: name of a test, to see which clashes the change resolves or creates.")));

    static ReplaceRequest Replacement(JsonElement a) => new()
    {
        Ids = MoveElements(a).Select(e => e.Id).ToList(),
        SameTypeAs = a.Number("sameTypeAs") is double same ? (long)same : null,
        Level = a.Str("level"),
        TypeId = a.Number("typeId") is double type ? (long)type : null,
        WidthMm = a.Number("widthMm"), HeightMm = a.Number("heightMm"), DiameterMm = a.Number("diameterMm"),
    };

    static JsonObject BypassProps() => Props(
        ("test", Str("Name of the test to check against.")),
        ("id", Num("Id of the straight cable tray, conduit, pipe or duct, in the host model.")),
        ("obstacleId", Num("Id of the element to get past.")),
        ("obstacleDocument", Str("Name of the linked model the obstacle is in. Leave out for the host model.")),
        ("dxMm", Num("Offset of the raised part along x.")), ("dyMm", Num("Offset along y.")), ("dzMm", Num("Offset along z: positive goes over, negative under.")),
        ("angle", Num("Angle of the ramps in degrees, 15 to 90. Default 45.")),
        ("marginMm", Num("How far before and after the obstacle the raised part runs. Default 100.")),
        ("moreObstacles", StrList("Other obstacles in the same stretch, as id for the host model or 'linked model name:id'.")),
        ("direction", Str("Instead of dxMm/dyMm/dzMm: over, under, left, right, or auto to try them all. Needs clearanceMm.")),
        ("clearanceMm", Num("With direction: the distance to keep between the piece and the obstacles. Ask the user.")));

    static List<ElementRef> MoreObstacles(JsonElement a)
    {
        var refs = new List<ElementRef>();
        foreach (string text in a.List("moreObstacles"))
        {
            int at = text.LastIndexOf(':');
            string document = at < 0 ? "" : text[..at].Trim();
            string number = at < 0 ? text : text[(at + 1)..];
            refs.Add(long.TryParse(number.Trim(), out long id) ? new ElementRef(document, id) : throw new ArgumentException($"'{text}' is not an element id."));
        }
        return refs;
    }

    static JsonObject SelectionProps(params (string Name, JsonObject Schema)[] more) => Props(new[]
    {
        ("ids", StrList("Ids of the elements, in the host model.")),
        ("sameTypeAs", Num("Instead of ids: the id of one element; all the elements of its type.")),
        ("level", Str("With sameTypeAs: only those on this level.")),
    }.Concat(more).ToArray());

    static SetParameterRequest ParameterRequest(JsonElement a) => new()
    {
        Ids = MoveElements(a).Select(e => e.Id).ToList(),
        SameTypeAs = a.Number("sameTypeAs") is double same ? (long)same : null,
        Level = a.Str("level"),
        Name = a.Str("name") ?? "",
        Value = a.Str("value") ?? "",
    };

    /// <summary>The elements named by 'ids' and 'id', in the host model.</summary>
    static List<ElementRef> MoveElements(JsonElement a)
    {
        var ids = new List<long>();
        foreach (string text in a.List("ids"))
            ids.Add(long.TryParse(text, out long id) ? id : throw new ArgumentException($"'{text}' is not an element id."));
        if (a.Number("id") is double one) ids.Add((long)one);
        return ids.Distinct().Select(id => new ElementRef("", id)).ToList();
    }

    /// <summary>A picture goes to the assistant inside the answer: past this size it would not fit.</summary>
    const int MaxImageBytes = 700_000;

    static DateTime? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
                   System.Globalization.DateTimeStyles.AssumeLocal | System.Globalization.DateTimeStyles.AdjustToUniversal, out DateTime when)
            ? when
            : throw new ArgumentException($"'{text}' is not a date: write it like 2026-12-14 or 2026-12-14T09:00.");
    }

    static T ParseEnum<T>(string text) where T : struct, Enum =>
        Enum.TryParse(text, ignoreCase: true, out T value) && Enum.IsDefined(value)
            ? value
            : throw new ArgumentException($"'{text}' is not one of {string.Join(", ", Enum.GetNames<T>())}.");

    // ---- schema helpers --------------------------------------------------

    static JsonObject Str(string description) => new() { ["type"] = "string", ["description"] = description };
    static JsonObject Num(string description) => new() { ["type"] = "number", ["description"] = description };
    static JsonObject Bool(string description) => new() { ["type"] = "boolean", ["description"] = description };
    static JsonObject StrList(string description) => new()
    {
        ["type"] = "array",
        ["items"] = new JsonObject { ["type"] = "string" },
        ["description"] = description,
    };

    static JsonObject Props(params (string Name, JsonObject Schema)[] items)
    {
        var props = new JsonObject();
        foreach ((string name, JsonObject schema) in items) props[name] = schema;
        return props;
    }

    static JsonObject With(JsonObject props, params (string Name, JsonObject Schema)[] more)
    {
        var copy = (JsonObject)props.DeepClone();
        foreach ((string name, JsonObject schema) in more) copy[name] = schema;
        return copy;
    }

    static JsonObject Schema(JsonObject props, params string[] required)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = props.Parent is null ? props : props.DeepClone() };
        if (required.Length > 0) schema["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray());
        return schema;
    }
}

/// <summary>Lenient reading of tool arguments: a missing or null argument is simply absent.</summary>
public static class JsonArgs
{
    static bool Get(JsonElement e, string name, out JsonElement value)
    {
        value = default;
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;
    }

    public static string? Str(this JsonElement e, string name) =>
        Get(e, name, out JsonElement v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()) : null;

    public static double? Number(this JsonElement e, string name)
    {
        if (!Get(e, name, out JsonElement v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double d)) return d;
        throw new ArgumentException($"'{name}' must be a number.");
    }

    public static bool? Flag(this JsonElement e, string name)
    {
        if (!Get(e, name, out JsonElement v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new ArgumentException($"'{name}' must be true or false."),
        };
    }

    public static List<string> List(this JsonElement e, string name)
    {
        if (!Get(e, name, out JsonElement v)) return new List<string>();
        if (v.ValueKind == JsonValueKind.String) return new List<string> { v.GetString()! };
        if (v.ValueKind != JsonValueKind.Array) throw new ArgumentException($"'{name}' must be a list.");
        return v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : x.GetRawText()).ToList();
    }
}
