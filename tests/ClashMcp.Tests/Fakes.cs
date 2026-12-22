using ClashMcp.Core;

namespace ClashMcp.Tests;

/// <summary>A model made of whatever the test puts in it.</summary>
sealed class FakeSource : IModelSource
{
    public readonly string Dir = Path.Combine(Path.GetTempPath(), "clash-mcp-tests", Guid.NewGuid().ToString("N"));
    public List<RawClash> Next = new();
    public List<ElementRef> Shown = new();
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
    };

    public IReadOnlyList<RawClash> FindClashes(TestDefinition test, Action<int, int> progress)
    {
        progress(0, Next.Count);
        if (DelayMs > 0) Thread.Sleep(DelayMs);
        if (Fail is not null) throw Fail;
        progress(Next.Count, Next.Count);
        return Next.ToList();
    }

    public ElementInfo? GetElement(ElementRef element) =>
        Next.SelectMany(c => new[] { c.A, c.B }).FirstOrDefault(e => e.Id == element.Id && e.Document == element.Document);

    public void Show(IReadOnlyList<ElementRef> elements, bool sectionBox) => Shown = elements.ToList();
}

sealed class FakeApprover : IApprover
{
    public Decision Answer = Decision.Approved;
    public int Asked;
    public string UserName => "tester";
    public Decision ConfirmRule(Rule rule, RulePreview preview) { Asked++; return Answer; }
    public Decision ConfirmAcceptance(IReadOnlyList<Clash> clashes, string? note) { Asked++; return Answer; }
}

static class Make
{
    public static ElementInfo El(long id, string category, string? system = null, double? size = null, string? level = "L1",
        string document = "", params (string, string)[] parameters)
    {
        var e = new ElementInfo
        {
            Id = id, UniqueId = "u" + id, Category = category, Name = category + " type", System = system,
            SizeMm = size, Level = level, Document = document,
        };
        foreach ((string k, string v) in parameters) e.Params[k] = v;
        return e;
    }

    public static RawClash Raw(ElementInfo a, ElementInfo b, double volume = 100, bool verified = true) =>
        new() { A = a, B = b, VolumeCm3 = volume, Verified = verified, X = 1, Y = 2, Z = 3 };

    public static (ClashService Service, FakeSource Source, FakeApprover Approver) Service()
    {
        var source = new FakeSource();
        var approver = new FakeApprover();
        var service = new ClashService(source, approver);
        service.SaveTest(new TestDefinition { Name = "pipes-beams", CategoriesA = { "Pipes" }, CategoriesB = { "Structural Framing" } });
        return (service, source, approver);
    }

    public static Rule Rule(Severity severity, params Condition[] conditions) =>
        new() { Name = "rule", Reason = "because", Severity = severity, Conditions = conditions.ToList() };

    public static Condition If(string field, string op, string? value = null, string side = "any") =>
        new() { Field = field, Op = op, Value = value, Side = side };
}
