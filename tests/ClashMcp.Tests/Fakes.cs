using ClashMcp.Core;

namespace ClashMcp.Tests;

/// <summary>A model made of whatever the test puts in it.</summary>
sealed class FakeSource : IModelSource
{
    public readonly string Dir = Path.Combine(Path.GetTempPath(), "clash-mcp-tests", Guid.NewGuid().ToString("N"));
    public List<RawClash> Next = new();
    public List<ElementRef> Shown = new();
    public int Shows;
    /// <summary>The picture a view gives when one is asked for; null when it cannot be taken.</summary>
    public byte[]? Picture;
    public ImageKind LastImage;
    /// <summary>The colours the view of the register has now, and the views saved in the model.</summary>
    public Dictionary<ElementRef, (byte R, byte G, byte B)> Colored = new();
    public int ColorCalls;
    public Dictionary<string, List<ElementRef>> Views = new();
    public List<string> Warnings = new();
    public List<GeometryPart> Parts = new();
    /// <summary>When set, a search asked with OnlyChanged checks only these elements.</summary>
    public List<string>? Changed;
    public List<RawClash> AfterMove = new();
    /// <summary>What a workshared model would say about the element to move.</summary>
    public EditStatus Edit = new();
    public (ElementRef Element, double X, double Y, double Z)? Moved;
    public List<ElementRef> MovedAll = new();
    public List<ElementRef> LastTried = new();
    /// <summary>What is joined to each element, by id, and what is fixed on it.</summary>
    public Dictionary<long, long[]> Runs = new();
    public Dictionary<long, long[]> HostedOn = new();
    public List<long> Strained = new();
    public string LastFollow = "";
    public bool Open = true;
    public int DelayMs;
    public Exception? Fail;

    public string StorePath => Path.Combine(Dir, "model.clash.json");

    public ModelInfo GetModel() =>
        Open ? new ModelInfo { Title = "model", StorePath = StorePath } : throw new InvalidOperationException("No model is open.");

    public ModelSummary Describe() => new()
    {
        Title = "model",
        Levels = { "L1", "L2" },
        Categories = { ["Pipes"] = 10, ["Structural Framing"] = 40 },
        CategoryCodes = { ["Pipes"] = "OST_PipeCurves", ["Structural Framing"] = "OST_StructuralFraming" },
    };

    public IReadOnlyList<GeometryPart> DescribeGeometry(IReadOnlyList<string> categories) =>
        Parts.Where(p => categories.Contains(p.Category, StringComparer.OrdinalIgnoreCase))
             .Select(p => new GeometryPart { Category = p.Category, Subcategory = p.Subcategory, Parameter = p.Parameter, SwitchedOn = p.SwitchedOn, Elements = p.Elements, Solids = p.Solids, AverageVolumeCm3 = p.AverageVolumeCm3, AlwaysExcluded = p.AlwaysExcluded }).ToList();

    static bool Excluded(RawClash c, IReadOnlyList<GeometryExclusion> exclusions) =>
        exclusions.Any(x => x.Covers(c.A.Category, c.A.Part) || x.Covers(c.B.Category, c.B.Part));

    /// <summary>Like the real search: a clash on an excluded part is not reported, and it stops when asked.</summary>
    public SearchResult FindClashes(TestDefinition test, SearchOptions options)
    {
        List<RawClash> kept = Next.Where(c => !Excluded(c, options.Exclusions)).ToList();
        options.Progress(0, Next.Count);
        for (int waited = 0; waited < DelayMs; waited += 20)
        {
            options.Cancel.ThrowIfCancellationRequested();
            Thread.Sleep(20);
        }
        if (Fail is not null) throw Fail;
        options.Progress(Next.Count, Next.Count);
        var result = new SearchResult { Clashes = kept, Warnings = Warnings.ToList() };
        if (options.OnlyChanged && Changed is not null)
        {
            result.CheckedRefs = Changed.ToList();
            result.Clashes = kept.Where(c => Changed.Contains(c.A.Ref()) || Changed.Contains(c.B.Ref())).ToList();
        }
        return result;
    }

    public SearchResult TryMove(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, TestDefinition test, SearchOptions options)
    {
        LastTried = elements.ToList();
        return new() { Clashes = AfterMove.Where(c => !Excluded(c, options.Exclusions)).ToList() };
    }

    public MoveSet Together(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, string follow, int limit)
    {
        LastFollow = follow;
        var set = new MoveSet { Named = elements.Select(e => e.Id).ToList() };
        set.Connected = set.Named.SelectMany(id => Runs.GetValueOrDefault(id, Array.Empty<long>())).ToList();
        if (follow != "run") set.Hosted = set.Named.SelectMany(id => HostedOn.GetValueOrDefault(id, Array.Empty<long>())).ToList();
        set.Strained = Strained.ToList();
        return set;
    }

    public BypassPlan Jump = new();
    public BypassRequest? Jumped;
    public Dictionary<string, BypassPlan?> JumpToward = new();
    public BypassPlan TryBypass(BypassRequest request, TestDefinition test, SearchOptions options)
    {
        if (request.Direction is null || !JumpToward.TryGetValue(request.Direction, out BypassPlan? plan)) return Jump;
        return plan ?? throw new InvalidOperationException("does not fit");
    }
    public BypassResult Bypass(BypassRequest request)
    {
        Jumped = request;
        return new BypassResult
        {
            Segments = { 901, 902, 903, 904 }, Fittings = { 911, 912, 913, 914 }, Copied = { "Workset", "Impianto" }, NotCopied = { "Coperchio → 911" },
            Undo = new UndoData { Kind = "bypass", Piece = request.Id, Tail = 904, Remove = new() { 901, 902, 903, 904, 911, 912, 913, 914 }, Stays = new double[3], End = new double[3] },
        };
    }

    public List<TypeInfo> Types = new();
    public ReplacePlan Swap = new();
    public ReplaceRequest? Swapped;
    public List<TypeInfo> ListTypes(string category, string? nameContains) =>
        Types.Where(t => nameContains is null || t.Label().Contains(nameContains, StringComparison.OrdinalIgnoreCase)).ToList();
    public ReplacePlan TryReplace(ReplaceRequest request, TestDefinition? test, SearchOptions options, int limit) => Swap;
    public ReplaceResult Replace(ReplaceRequest request, int limit)
    {
        Swapped = request;
        return new ReplaceResult { Changed = Swap.Elements.ToList(), Restored = { "Impianto → 1" }, Lost = Swap.Lost.ToList() };
    }

    public ParameterPlan Param = new();
    public SetParameterRequest? ParamWritten;
    public ParameterPlan TrySetParameter(SetParameterRequest request, int limit) => Param;
    public ParameterResult SetParameter(SetParameterRequest request, int limit)
    {
        ParamWritten = request;
        return new ParameterResult
        {
            Changed = Param.ToChange.ToList(),
            Undo = new UndoData { Kind = "parameter", Parameter = request.Name, Values = Param.ToChange.Select(id => new ParameterUndoItem { Id = id, Storage = "String", Text = "prima" }).ToList() },
        };
    }

    public BuriedModel Buried = new();
    public BuriedSettings? LastBuried;
    public BuriedModel ReadBuried(BuriedSettings settings) { LastBuried = settings; return Buried; }

    public EditStatus EditState(IReadOnlyList<ElementRef> elements) => Edit;

    public void Move(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm)
    {
        MovedAll = elements.ToList();
        Moved = (elements[0], dxMm, dyMm, dzMm);
    }

    public ElementInfo? GetElement(ElementRef element) =>
        Next.SelectMany(c => new[] { c.A, c.B }).FirstOrDefault(e => e.Id == element.Id && e.Document == element.Document);

    /// <summary>Elements that are no longer in the model, and the undos done.</summary>
    public HashSet<long> Gone = new();
    public List<UndoData> Undone = new();

    public UndoCheck CheckUndo(UndoData undo)
    {
        var check = new UndoCheck { Warnings = { "If the elements were changed by hand after this change, check the result." } };
        foreach (long id in undo.Needed().Distinct())
            if (Gone.Contains(id)) check.Missing.Add(id);
            else check.Touched.Add(id);
        return check;
    }

    public UndoResult Undo(UndoData undo)
    {
        Undone.Add(undo);
        return new UndoResult { Restored = undo.Needed().Take(1).ToList(), Removed = undo.Kind == "bypass" ? undo.Remove!.ToList() : new() };
    }

    public List<string> ListViews(string prefix) => Views.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    public List<string> DeleteViews(IReadOnlyList<string> names) => names.Where(n => n != "Clash-MCP" && Views.Remove(n)).ToList();

    public ColorResult ColorView(IReadOnlyList<ElementColor> colors, IReadOnlyList<ElementRef> previous)
    {
        ColorCalls++;
        var result = new ColorResult { View = "Clash-MCP" };
        foreach (ElementRef r in previous)
            if (Colored.Remove(r)) result.Cleared++;
        foreach (ElementColor c in colors)
        {
            if (c.Element.Document.Length > 0) { result.Linked++; continue; }
            Colored[c.Element] = (c.R, c.G, c.B);
            result.Colored++;
        }
        return result;
    }

    public List<GroupViewResult> SaveViews(IReadOnlyList<GroupView> views) => views.Select(v =>
    {
        string outcome = Views.ContainsKey(v.Name) ? "updated" : "created";
        Views[v.Name] = v.Elements.ToList();
        return new GroupViewResult { Name = v.Name, Outcome = outcome };
    }).ToList();

    public ViewImage? Show(IReadOnlyList<ElementRef> elements, bool sectionBox, ImageKind image = ImageKind.None)
    {
        Shown = elements.ToList();
        Shows++;
        LastImage = image;
        if (image == ImageKind.None || Picture is null) return null;
        return new ViewImage(image == ImageKind.Png ? "image/png" : "image/jpeg", Picture);
    }
}

sealed class FakeApprover : IApprover
{
    public Decision Answer = Decision.Approved;
    public int Asked;
    public int LastAffected;
    public MoveOutcome? LastMove;
    public BypassOutcome? LastJump;
    public Decision ConfirmBuriedSettings(BuriedSettings settings) { Asked++; return Answer; }
    public Decision ConfirmBypass(BypassOutcome outcome) { Asked++; LastJump = outcome; return Answer; }
    public ReplaceOutcome? LastSwap;
    public Decision ConfirmReplace(ReplaceOutcome outcome) { Asked++; LastSwap = outcome; return Answer; }
    public Decision ConfirmParameter(ParameterOutcome outcome) { Asked++; return Answer; }
    public Decision ConfirmParameterNames(StudioNames names) { Asked++; return Answer; }
    public UndoOutcome? LastUndo;
    public Decision ConfirmUndo(UndoOutcome outcome) { Asked++; LastUndo = outcome; return Answer; }
    public Decision ConfirmDeleteViews(IReadOnlyList<string> names) { Asked++; return Answer; }
    public string UserName => "tester";
    public Decision ConfirmRule(Rule rule, RulePreview preview) { Asked++; return Answer; }
    public int LastRulesAsked;
    public Decision ConfirmRules(IReadOnlyList<(Rule Rule, RulePreview Preview)> rules) { Asked++; LastRulesAsked = rules.Count; return Answer; }
    public Decision ConfirmAcceptance(IReadOnlyList<Clash> clashes, string? note) { Asked++; return Answer; }
    public Decision ConfirmExclusion(GeometryExclusion exclusion, int openClashes) { Asked++; LastAffected = openClashes; return Answer; }
    public Decision ConfirmMove(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, MoveOutcome outcome) { Asked++; LastMove = outcome; return Answer; }
}

static class Make
{
    public static ElementInfo El(long id, string category, string? system = null, double? size = null, string? level = "L1",
        string document = "", string? part = null, params (string, string)[] parameters)
    {
        var e = new ElementInfo
        {
            Id = id, UniqueId = "u" + id, Category = category, Name = category + " type", System = system,
            SizeMm = size, Level = level, Document = document, Part = part,
        };
        foreach ((string k, string v) in parameters) e.Params[k] = v;
        return e;
    }

    public static RawClash Raw(ElementInfo a, ElementInfo b, double volume = 100, bool verified = true, string? relation = null) =>
        new() { A = a, B = b, VolumeCm3 = volume, Verified = verified, Relation = relation, X = 1, Y = 2, Z = 3 };

    public static (ClashService Service, FakeSource Source, FakeApprover Approver) Service()
    {
        var source = new FakeSource();
        var approver = new FakeApprover();
        var service = new ClashService(source, approver, Path.Combine(source.Dir, "nomi-parametri.json"));
        service.SaveTest(new TestDefinition { Name = "pipes-beams", CategoriesA = { "Pipes" }, CategoriesB = { "Structural Framing" } });
        return (service, source, approver);
    }

    public static Rule Rule(Severity severity, params Condition[] conditions) =>
        new() { Name = "rule", Reason = "because", Severity = severity, Conditions = conditions.ToList() };

    public static Condition If(string field, string op, string? value = null, string side = "any") =>
        new() { Field = field, Op = op, Value = value, Side = side };
}
