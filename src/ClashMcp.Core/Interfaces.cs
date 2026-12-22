namespace ClashMcp.Core;

/// <summary>
/// The model the register works on. The Revit add-in implements it with the Revit API;
/// the tests implement it with made-up data. Implementations do their own thread marshalling.
/// </summary>
public interface IModelSource
{
    /// <summary>Throws InvalidOperationException when no model is open.</summary>
    ModelInfo GetModel();

    ModelSummary Describe();

    /// <summary>Runs the geometric search of a test. May take minutes; reports (done, total).</summary>
    IReadOnlyList<RawClash> FindClashes(TestDefinition test, Action<int, int> progress);

    /// <summary>Current data of one element with all its parameters, or null if it no longer exists.</summary>
    ElementInfo? GetElement(ElementRef element);

    /// <summary>Selects the elements and frames them in a 3D view.</summary>
    void Show(IReadOnlyList<ElementRef> elements, bool sectionBox);
}

public enum Decision { Approved, Rejected, Later }

/// <summary>
/// The person in front of the model. Anything that lowers the attention on a clash
/// (a rule, an accepted clash) takes effect only through this interface.
/// </summary>
public interface IApprover
{
    string UserName { get; }
    Decision ConfirmRule(Rule rule, RulePreview preview);
    Decision ConfirmAcceptance(IReadOnlyList<Clash> clashes, string? note);
}
