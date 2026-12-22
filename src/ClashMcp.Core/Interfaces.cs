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

    /// <summary>
    /// The parts of the geometry of the elements of the given categories: the body, the solids
    /// of each subcategory, and the solids that a yes/no family parameter shows and hides, so
    /// that non-physical geometry can be recognised before it produces clashes.
    /// </summary>
    IReadOnlyList<GeometryPart> DescribeGeometry(IReadOnlyList<string> categories);

    /// <summary>
    /// Runs the geometric search of a test. May take minutes.
    /// Solids covered by an exclusion are left out on both sides, also when the parameter that
    /// switches them is on in the model; solids switched off are never checked. Each element of a clash
    /// carries the part that clashes, preferring the body when several parts do.
    /// Throws OperationCanceledException when the options ask to stop.
    /// </summary>
    SearchResult FindClashes(TestDefinition test, SearchOptions options);

    /// <summary>
    /// What the element would clash with, in this test, if it were moved by the given distance.
    /// Nothing is changed in the model, and in a workshared model nothing is borrowed.
    /// </summary>
    SearchResult TryMove(ElementRef element, double dxMm, double dyMm, double dzMm, TestDefinition test, SearchOptions options);

    /// <summary>Whether the element can be changed now. It only reads: nothing is borrowed by asking.</summary>
    EditStatus EditState(ElementRef element);

    /// <summary>
    /// Moves the element in the model. In a workshared model the element is first borrowed from
    /// the central model in the name of the person at the model, and the move fails if it cannot be.
    /// </summary>
    void Move(ElementRef element, double dxMm, double dyMm, double dzMm);

    /// <summary>Current data of one element with all its parameters, or null if it no longer exists.</summary>
    ElementInfo? GetElement(ElementRef element);

    /// <summary>
    /// Selects the elements and frames them in a 3D view. When an image is asked for, returns a
    /// picture of that view, or null when it could not be taken.
    /// </summary>
    ViewImage? Show(IReadOnlyList<ElementRef> elements, bool sectionBox, ImageKind image = ImageKind.None);
}

public sealed class SearchOptions
{
    public IReadOnlyList<GeometryExclusion> Exclusions { get; set; } = Array.Empty<GeometryExclusion>();
    /// <summary>Called with (done, total) while the search goes on.</summary>
    public Action<int, int> Progress { get; set; } = (_, _) => { };
    public CancellationToken Cancel { get; set; }
    /// <summary>Check only the pairs with an element changed since the last full search of this test, when the source knows them.</summary>
    public bool OnlyChanged { get; set; }
}

/// <summary>What a search found, and what it could not do.</summary>
public sealed class SearchResult
{
    public List<RawClash> Clashes { get; set; } = new();
    /// <summary>
    /// Null when every pair of the test was checked. Otherwise the refs (ElementInfo.Ref or IdRef) of the
    /// elements that were checked again: only clashes with one of them can be told resolved.
    /// </summary>
    public List<string>? CheckedRefs { get; set; }
    /// <summary>Things the user must know about this run, like an exclusion that could not be applied.</summary>
    public List<string> Warnings { get; set; } = new();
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
    /// <param name="openClashes">Open clashes that exist only because of this geometry and would be removed.</param>
    Decision ConfirmExclusion(GeometryExclusion exclusion, int openClashes);
    Decision ConfirmMove(ElementRef element, double dxMm, double dyMm, double dzMm, MoveOutcome outcome);
}
