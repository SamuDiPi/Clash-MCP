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
    /// What the elements would clash with, in this test, if they were moved together by the given distance.
    /// Nothing is changed in the model, and in a workshared model nothing is borrowed.
    /// </summary>
    SearchResult TryMove(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, TestDefinition test, SearchOptions options);

    /// <summary>
    /// What has to move along with the given elements, for a move by the given distance, so that
    /// nothing bends. <paramref name="follow"/> says how far to go:
    /// "run": the pipes, ducts, trays and fittings joined to them, up to the next junction or equipment;
    /// "connected": through junctions too, with what is fixed on the moved elements and what is joined
    /// to that, stopping at straight pieces that run in the direction of the move (they take it up by
    /// changing length) and at equipment;
    /// "context": as connected, plus the pieces that merely sit on a moved element.
    /// Stops when more than <paramref name="limit"/> elements are found: the caller checks the count.
    /// </summary>
    MoveSet Together(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, string follow, int limit);

    /// <summary>Whether the elements can be changed now. It only reads: nothing is borrowed by asking.</summary>
    EditStatus EditState(IReadOnlyList<ElementRef> elements);

    /// <summary>
    /// Moves the elements together, as one change. In a workshared model they are first borrowed from
    /// the central model in the name of the person at the model, and nothing moves unless all of them can be.
    /// </summary>
    void Move(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm);

    /// <summary>
    /// Works out a jump of a straight cable tray or conduit over an obstacle and says what its new
    /// straight pieces would clash with in this test. Nothing is left changed in the model.
    /// </summary>
    BypassPlan TryBypass(BypassRequest request, TestDefinition test, SearchOptions options);

    /// <summary>
    /// Builds the jump as one change: cuts the piece, adds the new straight pieces and the fittings,
    /// and gives them the workset and the parameters to keep of the piece they are joined to.
    /// </summary>
    BypassResult Bypass(BypassRequest request);

    /// <summary>The types loaded in the open model for a category, with how many elements have each.</summary>
    List<TypeInfo> ListTypes(string category, string? nameContains);

    /// <summary>
    /// What a change of type or size would do. Where the model can be changed and undone without
    /// borrowing anything, it is tried: clashes with the test when given, parameters that go, joints that break.
    /// </summary>
    ReplacePlan TryReplace(ReplaceRequest request, TestDefinition? test, SearchOptions options, int limit);

    /// <summary>Changes the type or the size as one change, and writes back the parameters the change emptied.</summary>
    ReplaceResult Replace(ReplaceRequest request, int limit);

    /// <summary>What writing a value on a parameter of the elements would do: who has it, who has it read-only, the values now.</summary>
    ParameterPlan TrySetParameter(SetParameterRequest request, int limit);

    /// <summary>Writes the value as one change.</summary>
    ParameterResult SetParameter(SetParameterRequest request, int limit);

    /// <summary>
    /// The buried straight pieces chosen by the settings, with their network, their size, the depth of
    /// their top below the ground and what each end is joined to; and the chambers.
    /// </summary>
    BuriedModel ReadBuried(BuriedSettings settings);

    /// <summary>Current data of one element with all its parameters, or null if it no longer exists.</summary>
    ElementInfo? GetElement(ElementRef element);

    /// <summary>
    /// Selects the elements and frames them in a 3D view. When an image is asked for, returns a
    /// picture of that view, or null when it could not be taken.
    /// </summary>
    ViewImage? Show(IReadOnlyList<ElementRef> elements, bool sectionBox, ImageKind image = ImageKind.None);

    /// <summary>
    /// Colours elements of the host model in the 3D view of the register, after giving their normal look
    /// back to the <paramref name="previous"/> ones. An empty list of colours only takes the old ones away.
    /// The model itself does not change: only the look of that view.
    /// </summary>
    ColorResult ColorView(IReadOnlyList<ElementColor> colors, IReadOnlyList<ElementRef> previous);

    /// <summary>
    /// Creates a 3D view for each group, or updates the view with the same name, cut around its elements
    /// and with the phase of the project. Views are never deleted.
    /// </summary>
    List<GroupViewResult> SaveViews(IReadOnlyList<GroupView> views);

    /// <summary>Whether a change recorded in the history can still be undone: which elements are gone, what to look at. Nothing changes.</summary>
    UndoCheck CheckUndo(UndoData undo);

    /// <summary>Puts the model back as it was before the change, in one step of the modelling program.</summary>
    UndoResult Undo(UndoData undo);

    /// <summary>Names of the 3D views whose name starts with the prefix.</summary>
    List<string> ListViews(string prefix);

    /// <summary>Deletes the 3D views with these names, except the one open on screen; returns the names deleted.</summary>
    List<string> DeleteViews(IReadOnlyList<string> names);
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
    /// <summary>One question for several rules: they are approved or rejected together.</summary>
    Decision ConfirmRules(IReadOnlyList<(Rule Rule, RulePreview Preview)> rules);
    Decision ConfirmAcceptance(IReadOnlyList<Clash> clashes, string? note);
    /// <param name="openClashes">Open clashes that exist only because of this geometry and would be removed.</param>
    Decision ConfirmExclusion(GeometryExclusion exclusion, int openClashes);
    Decision ConfirmMove(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, MoveOutcome outcome);
    Decision ConfirmBypass(BypassOutcome outcome);
    Decision ConfirmReplace(ReplaceOutcome outcome);
    Decision ConfirmParameter(ParameterOutcome outcome);
    Decision ConfirmParameterNames(StudioNames names);
    Decision ConfirmBuriedSettings(BuriedSettings settings);
    Decision ConfirmUndo(UndoOutcome outcome);
    Decision ConfirmDeleteViews(IReadOnlyList<string> names);
}
