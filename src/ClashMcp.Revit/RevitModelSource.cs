using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashMcp.Core;

namespace ClashMcp.Revit;

/// <summary>The open Revit project, seen through the interface the register works on.</summary>
public sealed class RevitModelSource : IModelSource
{
    const double FeetToMm = 304.8, FeetToM = 0.3048, CubicFeetToCm3 = 28316.846592;
    const string ViewName = "Clash-MCP";
    /// <summary>How many elements of a category are read to describe its geometry.</summary>
    const int SampleSize = 300;
    const int MaxSwitchParameters = 40;
    const int MaxFamiliesToOpen = 25;

    readonly RevitBridge _bridge;
    readonly ChangeTracker? _tracker;

    public RevitModelSource(RevitBridge bridge, ChangeTracker? tracker = null)
    {
        _bridge = bridge;
        _tracker = tracker;
    }

    // ---- model -----------------------------------------------------------

    static Document ActiveDoc(UIApplication app)
    {
        Document? doc = app.ActiveUIDocument?.Document;
        if (doc is null) throw new InvalidOperationException("No model is open in Revit.");
        if (doc.IsFamilyDocument) throw new InvalidOperationException("The active document is a family, not a project.");
        return doc;
    }

    public ModelInfo GetModel() => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        return new ModelInfo { Title = doc.Title, StorePath = StorePath(doc) };
    });

    /// <summary>
    /// The register sits beside the model. For a workshared model that means beside the central
    /// model, so that everyone on the project reads and writes the same register.
    /// </summary>
    static string StorePath(Document doc)
    {
        string path = doc.PathName;
        if (doc.IsWorkshared)
        {
            try
            {
                string central = ModelPathUtils.ConvertModelPathToUserVisiblePath(doc.GetWorksharingCentralModelPath());
                if (Path.IsPathRooted(central) && Directory.Exists(Path.GetDirectoryName(central))) path = central;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // No central model reachable: the register stays beside the local copy.
            }
        }
        bool besideModel = !string.IsNullOrEmpty(path) && !doc.IsModelInCloud && Path.IsPathRooted(path);
        return besideModel
            ? Path.ChangeExtension(path, ".clash.json")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clash-MCP", SafeName(doc.Title) + ".clash.json");
    }

    static string SafeName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length == 0 ? "model" : name;
    }

    /// <summary>The host and every loaded link instance. Two instances of one link get different names.</summary>
    static List<ModelPart> Parts(Document doc, bool includeLinks)
    {
        var parts = new List<ModelPart> { new(doc, Transform.Identity, "") };
        if (!includeLinks) return parts;
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (RevitLinkInstance link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>())
        {
            Document? linked = link.GetLinkDocument();
            if (linked is null) continue; // not loaded
            int n = used[linked.Title] = used.GetValueOrDefault(linked.Title) + 1;
            parts.Add(new ModelPart(linked, link.GetTotalTransform(), n == 1 ? linked.Title : $"{linked.Title} #{n}"));
        }
        return parts;
    }

    static ModelPart PartNamed(List<ModelPart> parts, string name) =>
        parts.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"No linked model named '{name}' is loaded.");

    /// <summary>The name of a built-in category that is the same in every language, like OST_PipeCurves.</summary>
    static string? CodeOf(Category? category)
    {
        if (category is null || category.Id.Value >= 0) return null;
        var builtIn = (BuiltInCategory)(int)category.Id.Value;
        return Enum.IsDefined(typeof(BuiltInCategory), builtIn) ? builtIn.ToString() : null;
    }

    static bool InNames(Category? category, ICollection<string> names) =>
        category is not null && (names.Contains(category.Name) || (CodeOf(category) is string code && names.Contains(code)));

    public ModelSummary Describe() => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        List<ModelPart> parts = Parts(doc, true);
        var summary = new ModelSummary { Title = doc.Title };
        summary.Levels.AddRange(new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
            .OrderBy(l => l.ProjectElevation).Select(l => l.Name));
        summary.Links.AddRange(parts.Where(p => !p.IsHost).Select(p => p.Name));
        var counts = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (ModelPart part in parts)
        {
            foreach (Element e in new FilteredElementCollector(part.Doc).WhereElementIsNotElementType())
            {
                Category? category = e.Category;
                if (category is null || category.CategoryType != CategoryType.Model || e.ViewSpecific) continue;
                counts[category.Name] = counts.GetValueOrDefault(category.Name) + 1;
                if (!summary.CategoryCodes.ContainsKey(category.Name) && CodeOf(category) is string code)
                    summary.CategoryCodes[category.Name] = code;
            }
        }
        foreach ((string name, int count) in counts) summary.Categories[name] = count;
        return summary;
    });

    /// <summary>The elements of a model whose category has one of the given names or codes.</summary>
    static IEnumerable<Element> ElementsOf(Document doc, ICollection<string> categoryNames)
    {
        var filters = new List<ElementFilter>();
        foreach (Category category in doc.Settings.Categories)
            if (InNames(category, categoryNames))
                filters.Add(new ElementCategoryFilter(category.Id));
        if (filters.Count == 0) return Enumerable.Empty<Element>();
        ElementFilter filter = filters.Count == 1 ? filters[0] : new LogicalOrFilter(filters);
        return new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(filter);
    }

    static HashSet<string> NameSet(IEnumerable<string> names) => new(names, StringComparer.OrdinalIgnoreCase);

    // ---- element data ----------------------------------------------------

    static ElementInfo Info(ModelPart part, Element e, bool allParameters)
    {
        Document doc = part.Doc;
        Element? type = doc.GetElement(e.GetTypeId());
        var info = new ElementInfo
        {
            Id = e.Id.Value,
            UniqueId = e.UniqueId,
            Document = part.Name,
            Category = e.Category?.Name ?? "",
            CategoryCode = CodeOf(e.Category),
            Name = type is ElementType t ? $"{t.FamilyName} : {t.Name}" : e.Name,
            Level = LevelName(doc, e),
            System = Text(e, BuiltInParameter.RBS_SYSTEM_NAME_PARAM)
                     ?? e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsValueString()
                     ?? e.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsValueString(),
            Workset = WorksetName(doc, e),
            SizeMm = SizeMm(e),
            WidthMm = SideMm(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM),
            HeightMm = SideMm(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM),
            FireRating = FireRatingOf(doc, e, type),
            IfcGuid = IfcGuidOf(doc, e),
        };
        AddParameters(info.Params, e, allParameters);
        if (type is not null) AddParameters(info.Params, type, allParameters);
        return info;
    }

    /// <summary>The fire rating: from the parameter the studio named, else the standard one, on the element or its type.</summary>
    static string? FireRatingOf(Document doc, Element e, Element? type) =>
        (StudioNames.Current.FireRating is string name ? ParamText(doc, e, name) : null)
        ?? Text(e, BuiltInParameter.FIRE_RATING) ?? (type is null ? null : Text(type, BuiltInParameter.FIRE_RATING));

    /// <summary>The workset of the element, or null when its model is not workshared.</summary>
    static string? WorksetName(Document doc, Element e)
    {
        if (!doc.IsWorkshared) return null;
        try { return doc.GetWorksetTable().GetWorkset(e.WorksetId)?.Name; }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
    }

    /// <summary>The identifier the element has, or will have, in an IFC export of its model.</summary>
    static string? IfcGuidOf(Document doc, Element e)
    {
        string? written = Text(e, BuiltInParameter.IFC_GUID);
        if (written is not null) return written;
        try { return IfcGuid.FromGuid(ExportUtils.GetExportId(doc, e.Id)); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
    }

    static ElementInfo WithPart(ElementInfo info, string? part) => new()
    {
        Id = info.Id, UniqueId = info.UniqueId, IfcGuid = info.IfcGuid, Document = info.Document, Category = info.Category,
        CategoryCode = info.CategoryCode, Name = info.Name, Level = info.Level, System = info.System, Workset = info.Workset, SizeMm = info.SizeMm,
        Part = part, Params = info.Params,
    };

    static readonly BuiltInParameter[] LevelParameters =
    {
        BuiltInParameter.RBS_START_LEVEL_PARAM,
        BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM,
        BuiltInParameter.FAMILY_LEVEL_PARAM,
        BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM,
        BuiltInParameter.SCHEDULE_LEVEL_PARAM,
    };

    static string? LevelName(Document doc, Element e)
    {
        ElementId id = e.LevelId;
        foreach (BuiltInParameter bip in LevelParameters)
        {
            if (id != ElementId.InvalidElementId) break;
            Parameter? p = e.get_Parameter(bip);
            if (p is not null && p.StorageType == StorageType.ElementId) id = p.AsElementId();
        }
        return id == ElementId.InvalidElementId ? null : (doc.GetElement(id) as Level)?.Name;
    }

    static string? Text(Element e, BuiltInParameter bip)
    {
        string? s = e.get_Parameter(bip)?.AsString();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    static double? Length(Element e, BuiltInParameter bip)
    {
        Parameter? p = e.get_Parameter(bip);
        return p is not null && p.HasValue && p.StorageType == StorageType.Double ? p.AsDouble() : null;
    }

    /// <summary>One side of a rectangular duct or tray, or null for anything else.</summary>
    static double? SideMm(Element e, BuiltInParameter duct, BuiltInParameter tray) =>
        (Length(e, duct) ?? Length(e, tray)) is double feet ? Math.Round(feet * FeetToMm, 1) : null;

    /// <summary>Diameter of a round element, or the larger side of a rectangular one.</summary>
    static double? SizeMm(Element e)
    {
        double? size = Length(e, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)
                    ?? Length(e, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM)
                    ?? Length(e, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM);
        if (size is null)
        {
            double? w = Length(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) ?? Length(e, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM);
            double? h = Length(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) ?? Length(e, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM);
            if (w is not null || h is not null) size = Math.Max(w ?? 0, h ?? 0);
        }
        return size is null ? null : Math.Round(size.Value * FeetToMm, 1);
    }

    static bool IsYesNo(Parameter p) =>
        p.StorageType == StorageType.Integer && p.Definition is not null && p.Definition.GetDataType() == SpecTypeId.Boolean.YesNo;

    /// <summary>
    /// Copies parameter values by name. In the register only short texts and yes/no values are kept,
    /// which is what rules compare; for a single element everything is read, as Revit displays it.
    /// </summary>
    static void AddParameters(Dictionary<string, string> into, Element e, bool all)
    {
        foreach (Parameter p in e.Parameters)
        {
            if (!all && into.Count >= 60) return;
            string? name = p.Definition?.Name;
            if (string.IsNullOrEmpty(name) || into.ContainsKey(name) || !p.HasValue) continue;
            string? value;
            if (IsYesNo(p)) value = p.AsInteger() == 1 ? "Yes" : "No";
            else if (p.StorageType == StorageType.String) value = p.AsString();
            else value = all ? p.AsValueString() : null;
            if (string.IsNullOrWhiteSpace(value) || (!all && value.Length > 60)) continue;
            into[name] = value;
        }
    }

    public ElementInfo? GetElement(ElementRef element) => _bridge.Run(app =>
    {
        ModelPart part = PartNamed(Parts(ActiveDoc(app), true), element.Document);
        Element? e = part.Doc.GetElement(new ElementId(element.Id));
        return e is null ? null : Info(part, e, allParameters: true);
    });

    // ---- search ----------------------------------------------------------

    /// <summary>An element taking part in a search. Its solids are read only when a candidate pair needs them.</summary>
    sealed class Item
    {
        public required int Part;
        public required long Id;
        /// <summary>True when the element is checked through its clearance zone, not its body.</summary>
        public required bool Zone;
        public required ModelPart Model;
        public required Element Element;
        /// <summary>The box of the whole element, grown by the clearance depth for a zone: never smaller than its solids.</summary>
        public required Box Rough;
        public List<PartSolid>? Solids;
        public ElementInfo? Info;
    }

    sealed class Run
    {
        public required Document Doc;
        public required List<ModelPart> Parts;
        public required TestDefinition Test;
        public required SearchOptions Options;
        public readonly SearchResult Result = new();
        public readonly Dictionary<(int, long, bool), Item?> Cache = new();
        public FamilySwitches? Switches;
        public int WithoutZone;
        public PhaseView? Phase;
        public bool PhaseRead;
        public double ClearanceFeet => (Test.ClearanceMm ?? 0) / FeetToMm;
        public bool IsClearance => Test.Kind == "clearance";
        public HashSet<string> NamesA => NameSet(Test.CategoriesA);
        public HashSet<string> NamesB => NameSet(Test.CategoriesB);
        public HashSet<string> AllNames => NameSet(Test.CategoriesA.Concat(Test.CategoriesB));
    }

    public SearchResult FindClashes(TestDefinition test, SearchOptions options) =>
        _bridge.Run(app => Search(ActiveDoc(app), test, options, _tracker));

    internal static SearchResult Search(Document doc, TestDefinition test, SearchOptions options, ChangeTracker? tracker)
    {
        var run = new Run { Doc = doc, Parts = Parts(doc, test.IncludeLinks), Test = test, Options = options };
        long startedAt = tracker?.Now() ?? 0;
        HashSet<long>? changed = options.OnlyChanged ? tracker?.ChangedSince(doc, test.Name) : null;

        PrepareSwitches(run); // opens families: must come before any transaction
        using var transaction = new Transaction(doc, "Clash-MCP: ricerca");
        try
        {
            SwitchOff(run, transaction);
            List<Item> a = Items(run, run.NamesA, run.IsClearance);
            List<Item> b = Items(run, run.NamesB, false);
            Pairs(run, a, b, changed is null ? null : item => item.Model.IsHost && changed.Contains(item.Id));
        }
        finally
        {
            if (transaction.HasStarted()) transaction.RollBack();
        }

        if (changed is not null)
        {
            run.Result.CheckedRefs = changed.Select(id => "#" + id).ToList();
            if (run.Parts.Count > 1) run.Result.Warnings.Add("Only the elements changed in the host model were checked again. Changes inside linked models are not seen: run the test in full after reloading a link.");
        }
        else tracker?.FullSearchDone(doc, test.Name, startedAt);

        if (run.Phase is not null)
            run.Result.Warnings.Add($"The model was checked as the views show it: {run.Phase.Text}. {run.Phase.Hidden} elements demolished earlier, of a later phase or hidden by the phase filter were left out. Save the test with phase '*' to check every element.");
        if (run.WithoutZone > 0)
            run.Result.Warnings.Add($"{run.WithoutZone} elements of side A have no front to measure a clearance from (not a family instance, or facing up or down) and were not checked.");
        if (run.Switches is not null)
            run.Result.Warnings.Add($"Exclusions by parameter were applied by recognising the solids inside the families, because the model is workshared, read-only or has links: {run.Switches.FamiliesInspected} families read, {run.Switches.SolidsRecognised} solids recognised. A solid whose size depends on instance parameters may not be recognised and is then checked like any other.");
        return run.Result;
    }

    /// <summary>The elements of the given categories, in every model, inside the level band.</summary>
    static List<Item> Items(Run run, HashSet<string> names, bool zone)
    {
        (double Low, double High)? band = run.Test.Level is null ? null : LevelBand(run.Doc, run.Test.Level);
        if (!run.PhaseRead)
        {
            run.PhaseRead = true;
            run.Phase = PhaseView.For(run.Doc, run.Test.Phase, run.Test.PhaseFilter, run.Result.Warnings);
        }
        var items = new List<Item>();
        for (int p = 0; p < run.Parts.Count; p++)
        {
            ModelPart part = run.Parts[p];
            foreach (Element e in ElementsOf(part.Doc, names))
            {
                run.Options.Cancel.ThrowIfCancellationRequested();
                if (run.Phase is not null && !run.Phase.Shows(part.Doc, e)) continue;
                (int, long, bool) key = (p, e.Id.Value, zone);
                if (!run.Cache.TryGetValue(key, out Item? item))
                {
                    Box rough = Box.Of(e.get_BoundingBox(null), part.IsHost ? null : part.ToHost);
                    if (zone) rough = rough.Grow(run.ClearanceFeet);
                    const double eps = 1e-6;
                    bool inBand = band is null || (rough.MaxZ > band.Value.Low + eps && rough.MinZ < band.Value.High - eps);
                    item = rough.IsEmpty || !inBand ? null
                        : new Item { Part = p, Id = e.Id.Value, Zone = zone, Model = part, Element = e, Rough = rough };
                    run.Cache[key] = item;
                }
                if (item is not null) items.Add(item);
            }
        }
        return items;
    }

    static List<PartSolid> SolidsOf(Run run, Item item)
    {
        if (item.Solids is not null) return item.Solids;
        string category = item.Element.Category?.Name ?? "";
        string? code = CodeOf(item.Element.Category);
        List<PartSolid> solids = Solids.Of(item.Model, item.Element, run.Switches)
            .Where(s => !run.Options.Exclusions.Any(x => x.Covers(category, s.Part) || (code is not null && x.Covers(code, s.Part))))
            .ToList();
        if (item.Zone)
        {
            List<PartSolid> zones = Solids.ClearanceZones(item.Model, item.Element, solids, run.ClearanceFeet, run.Test.ClearanceFaces);
            if (zones.Count == 0) run.WithoutZone++;
            solids = zones;
        }
        return item.Solids = solids;
    }

    /// <summary>
    /// Checks every pair of A and B whose boxes overlap. With <paramref name="only"/>, just the
    /// pairs where at least one element satisfies it.
    /// </summary>
    static void Pairs(Run run, List<Item> a, List<Item> b, Func<Item, bool>? only)
    {
        b = b.OrderBy(y => y.Rough.MinX).ToList();
        var seen = new HashSet<((int, long, bool), (int, long, bool))>();
        for (int i = 0; i < a.Count; i++)
        {
            run.Options.Cancel.ThrowIfCancellationRequested();
            run.Options.Progress(i, a.Count);
            Item x = a[i];
            bool xWanted = only is null || only(x);
            foreach (Item y in b)
            {
                if (y.Rough.MinX > x.Rough.MaxX) break; // b is sorted: nothing further can overlap
                if ((x.Part == y.Part && x.Id == y.Id) || !x.Rough.Overlaps(y.Rough)) continue;
                if (!xWanted && !only!(y)) continue;
                (int, long, bool) kx = (x.Part, x.Id, x.Zone), ky = (y.Part, y.Id, y.Zone);
                // A hard pair is the same whichever side each element came from; a zone pair is not.
                var pair = x.Zone || kx.CompareTo(ky) <= 0 ? (kx, ky) : (ky, kx);
                if (!seen.Add(pair)) continue;

                List<PartSolid> sx = SolidsOf(run, x), sy = SolidsOf(run, y);
                if (sx.Count == 0 || sy.Count == 0) continue;
                Solids.Hit? hit = Solids.Intersect(sx, sy);
                if (hit is null) continue;
                x.Info ??= Info(x.Model, x.Element, allParameters: false);
                y.Info ??= Info(y.Model, y.Element, allParameters: false);
                run.Result.Clashes.Add(new RawClash
                {
                    A = WithPart(x.Info, hit.PartA),
                    B = WithPart(y.Info, hit.PartB),
                    VolumeCm3 = hit.Volume * CubicFeetToCm3,
                    X = hit.Point.X * FeetToM,
                    Y = hit.Point.Y * FeetToM,
                    Z = hit.Point.Z * FeetToM,
                    Verified = hit.Verified,
                    Relation = x.Zone ? null : Relation(x, y),
                });
            }
        }
        run.Options.Progress(a.Count, a.Count);
    }

    /// <summary>"hosted" or "connected" when two elements of one model overlap because of how they are built.</summary>
    static string? Relation(Item x, Item y)
    {
        if (x.Part != y.Part) return null;
        try
        {
            Element a = x.Element, b = y.Element;
            if (HostedIn(a, b) || HostedIn(b, a)) return "hosted";
            if (ConnectedTo(a, b.Id) || ConnectedTo(b, a.Id)) return "connected";
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // An element that cannot say what it is attached to is treated as unrelated.
        }
        return null;
    }

    static bool HostedIn(Element e, Element other) =>
        e is FamilyInstance instance && (instance.Host?.Id == other.Id || instance.SuperComponent?.Id == other.Id);

    static bool ConnectedTo(Element e, ElementId otherId)
    {
        ConnectorSet? connectors = e switch
        {
            MEPCurve curve => curve.ConnectorManager?.Connectors,
            FamilyInstance instance => instance.MEPModel?.ConnectorManager?.Connectors,
            _ => null,
        };
        if (connectors is null) return false;
        foreach (Connector connector in connectors)
            foreach (Connector other in connector.AllRefs)
                if (other.Owner?.Id == otherId) return true;
        return false;
    }

    /// <summary>The heights between a level of the host model and the next one above it, in host coordinates.</summary>
    static (double Low, double High) LevelBand(Document doc, string levelName)
    {
        List<Level> levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
        int i = levels.FindIndex(l => string.Equals(l.Name, levelName, StringComparison.OrdinalIgnoreCase));
        if (i < 0) throw new ArgumentException($"The model has no level named '{levelName}'.");
        return (levels[i].ProjectElevation, i + 1 < levels.Count ? levels[i + 1].ProjectElevation : double.MaxValue);
    }

    static List<GeometryExclusion> ByParameter(Run run) => run.Options.Exclusions.Where(x => x.Parameter is not null).ToList();

    /// <summary>True when the host model can have a parameter switched off for the time of a search.</summary>
    static bool CanSwitch(Document doc) => !doc.IsReadOnly && !doc.IsWorkshared;

    /// <summary>
    /// Where a parameter cannot be switched off (workshared or read-only host, any link), reads the
    /// families that have an excluded parameter so their switched solids can be recognised.
    /// </summary>
    static void PrepareSwitches(Run run)
    {
        List<GeometryExclusion> byParameter = ByParameter(run);
        if (byParameter.Count == 0 || (CanSwitch(run.Doc) && run.Parts.Count == 1)) return;
        run.Switches = new FamilySwitches();
        HashSet<string> names = run.AllNames;
        foreach (ModelPart part in run.Parts)
        {
            if (part.IsHost && CanSwitch(run.Doc)) continue;
            foreach (Element e in ElementsOf(part.Doc, names))
            {
                run.Options.Cancel.ThrowIfCancellationRequested();
                if (e is not FamilyInstance instance) continue;
                if (byParameter.Any(x => e.LookupParameter(x.Parameter!) is not null || instance.Symbol?.LookupParameter(x.Parameter!) is not null))
                    run.Switches.Inspect(part.Doc, e);
            }
        }
    }

    /// <summary>
    /// Solids switched by an excluded yes/no parameter are removed by switching the parameter off
    /// for the time of the search, inside a transaction that the caller always rolls back.
    /// </summary>
    static void SwitchOff(Run run, Transaction transaction)
    {
        List<GeometryExclusion> byParameter = ByParameter(run);
        if (byParameter.Count == 0 || !CanSwitch(run.Doc)) return;
        if (!transaction.HasStarted()) transaction.Start();
        var types = new HashSet<ElementId>();
        foreach (GeometryExclusion x in byParameter)
        {
            HashSet<string> categories = x.Category is null ? run.AllNames : NameSet(new[] { x.Category });
            foreach (Element e in ElementsOf(run.Doc, categories))
            {
                SetYesNo(e, x.Parameter!, 0);
                ElementId typeId = e.GetTypeId();
                if (typeId != ElementId.InvalidElementId && types.Add(typeId) && run.Doc.GetElement(typeId) is Element type)
                    SetYesNo(type, x.Parameter!, 0);
            }
        }
        run.Doc.Regenerate();
    }

    static bool SetYesNo(Element e, string parameterName, int value)
    {
        Parameter? p = e.LookupParameter(parameterName);
        if (p is null || p.IsReadOnly || !IsYesNo(p) || p.AsInteger() == value) return false;
        try { return p.Set(value); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; }
    }

    // ---- moving an element -----------------------------------------------

    static XYZ FeetVector(double dxMm, double dyMm, double dzMm) => new(dxMm / FeetToMm, dyMm / FeetToMm, dzMm / FeetToMm);

    static Element HostElement(Document doc, ElementRef element)
    {
        if (element.Document.Length > 0) throw new InvalidOperationException("Only elements of the host model can be moved, not those of a linked model.");
        if (doc.IsReadOnly) throw new InvalidOperationException("The model is read-only.");
        return doc.GetElement(new ElementId(element.Id)) ?? throw new KeyNotFoundException($"No element with id {element.Id} in the host model.");
    }

    /// <summary>The elements of the host model with these references, each checked to exist.</summary>
    static List<Element> HostElements(Document doc, IReadOnlyList<ElementRef> elements)
    {
        if (elements.Count == 0) throw new ArgumentException("No element was given.");
        return elements.Select(r => HostElement(doc, r)).ToList();
    }

    public SearchResult TryMove(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, TestDefinition test, SearchOptions options) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        List<Element> moved = HostElements(doc, elements);
        var run = new Run { Doc = doc, Parts = Parts(doc, test.IncludeLinks), Test = test, Options = options };
        if (!moved.Any(e => InNames(e.Category, run.AllNames))) throw new ArgumentException("None of these elements is in the categories of this test.");
        var ids = new HashSet<long>(moved.Select(e => e.Id.Value));
        XYZ by = FeetVector(dxMm, dyMm, dzMm);
        PrepareSwitches(run); // opens families: must come before any transaction

        // In a workshared model even a change that is undone may leave the elements borrowed from the
        // central model: there the move is tried on a copy of the geometry and the model is not touched.
        if (doc.IsWorkshared) return TryMoveOnCopy(run, ids, by);

        using var transaction = new Transaction(doc, "Clash-MCP: prova di spostamento");
        try
        {
            transaction.Start();
            SwitchOff(run, transaction);
            ElementTransformUtils.MoveElements(doc, moved.Select(e => e.Id).ToList(), by);
            doc.Regenerate();
            Pairs(run, Items(run, run.NamesA, run.IsClearance), Items(run, run.NamesB, false), item => item.Model.IsHost && ids.Contains(item.Id));
        }
        finally
        {
            if (transaction.HasStarted()) transaction.RollBack();
        }
        return run.Result;
    });

    /// <summary>
    /// The clashes the elements would have if their solids were shifted, computed without changing the
    /// model. Elements that would move along with them (hosted on them, connected to them) stay where they are.
    /// </summary>
    static SearchResult TryMoveOnCopy(Run run, HashSet<long> ids, XYZ by)
    {
        List<Item> a = Items(run, run.NamesA, run.IsClearance);
        List<Item> b = Items(run, run.NamesB, false);
        Transform shift = Transform.CreateTranslation(by);
        foreach (Item item in a.Concat(b).Where(i => i.Model.IsHost && ids.Contains(i.Id)).Distinct().ToList())
        {
            item.Solids = SolidsOf(run, item)
                .Select(s => new PartSolid(SolidUtils.CreateTransformed(s.Solid, shift), s.Part, s.Box.Shift(by.X, by.Y, by.Z), s.Volume))
                .ToList();
            item.Rough = item.Rough.Shift(by.X, by.Y, by.Z);
        }
        Pairs(run, a, b, item => item.Model.IsHost && ids.Contains(item.Id));
        run.Result.Warnings.Add("The model is workshared: the move was computed on a copy of the geometry, so that nothing is borrowed from the central model. Elements that would move along with the ones named, hosted on them or connected to them, were not considered.");
        return run.Result;
    }

    // Fittings and accessories are part of the run they sit in; anything else with connectors is equipment.
    static readonly HashSet<long> RunPieces = new()
    {
        (long)BuiltInCategory.OST_PipeFitting, (long)BuiltInCategory.OST_PipeAccessory,
        (long)BuiltInCategory.OST_DuctFitting, (long)BuiltInCategory.OST_DuctAccessory,
        (long)BuiltInCategory.OST_ConduitFitting, (long)BuiltInCategory.OST_CableTrayFitting,
    };

    static bool IsRunPiece(Element e) => e is FamilyInstance && e.Category is not null && RunPieces.Contains(e.Category.Id.Value);

    static ConnectorSet? ConnectorsOf(Element e) => e switch
    {
        MEPCurve curve => curve.ConnectorManager?.Connectors,
        FamilyInstance instance => instance.MEPModel?.ConnectorManager?.Connectors,
        _ => null,
    };

    /// <summary>The elements of the host model joined to this one through its connectors.</summary>
    static List<Element> Neighbours(Element e)
    {
        var found = new Dictionary<long, Element>();
        try
        {
            ConnectorSet? connectors = ConnectorsOf(e);
            if (connectors is null) return new List<Element>();
            foreach (Connector connector in connectors)
                foreach (Connector other in connector.AllRefs)
                {
                    Element? owner = other.Owner;
                    if (owner is null || owner.Id == e.Id || owner is not (MEPCurve or FamilyInstance)) continue;
                    found[owner.Id.Value] = owner;
                }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // An element that cannot say what it is joined to is treated as joined to nothing more.
        }
        return found.Values.ToList();
    }

    /// <summary>The two ends of a straight piece, or null when it has no line to speak of.</summary>
    static (XYZ From, XYZ To)? Ends(Element e)
    {
        if ((e.Location as LocationCurve)?.Curve is not Curve curve) return null;
        XYZ from = curve.GetEndPoint(0), to = curve.GetEndPoint(1);
        return from.DistanceTo(to) < 1e-6 ? null : (from, to);
    }

    /// <summary>
    /// True when the piece runs in the direction of the move: it can stay where it is and take the
    /// move up by getting longer or shorter, and its slope does not change.
    /// </summary>
    static bool RunsAlong(Element e, XYZ direction)
    {
        if (Ends(e) is not (XYZ from, XYZ to)) return false;
        return Math.Abs(to.Subtract(from).Normalize().DotProduct(direction)) > 0.9995; // within about two degrees
    }

    /// <summary>Family instances fixed on each element of the host model, by the id of what they are fixed on.</summary>
    static Dictionary<long, List<Element>> FixedOn(Document doc)
    {
        var byHost = new Dictionary<long, List<Element>>();
        foreach (FamilyInstance instance in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
        {
            Element? on = instance.Host ?? instance.SuperComponent;
            if (on is null || on is Level) continue;
            if (!byHost.TryGetValue(on.Id.Value, out List<Element>? list)) byHost[on.Id.Value] = list = new List<Element>();
            list.Add(instance);
        }
        return byHost;
    }

    /// <summary>
    /// Pieces of installations that are fixed on nothing: the candidates for "it merely sits on it".
    /// Only families with connectors, so that a beam or a wall light never qualifies.
    /// </summary>
    static List<(Element Element, XYZ Point)> Loose(Document doc)
    {
        var loose = new List<(Element, XYZ)>();
        foreach (FamilyInstance instance in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
        {
            if (instance.SuperComponent is not null || (instance.Host is not null && instance.Host is not Level)) continue;
            if (instance.MEPModel?.ConnectorManager is null) continue;
            if ((instance.Location as LocationPoint)?.Point is XYZ point) loose.Add((instance, point));
        }
        return loose;
    }

    /// <summary>True when the point is on the straight piece or within a hand of it: half its section plus 150 mm.</summary>
    static bool SitsOn(XYZ point, Element piece)
    {
        if ((piece.Location as LocationCurve)?.Curve is not Curve curve) return false;
        double reach = (SizeMm(piece) ?? 0) / 2 / FeetToMm + 150 / FeetToMm;
        return curve.Distance(point) <= reach;
    }

    public MoveSet Together(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, string follow, int limit) =>
        _bridge.Run(app => Gather(ActiveDoc(app), elements, dxMm, dyMm, dzMm, follow, limit));

    internal static MoveSet Gather(Document doc, IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, string follow, int limit)
    {
        var set = new MoveSet();
        var all = new Dictionary<long, Element>();
        var queue = new Queue<Element>();
        foreach (Element e in HostElements(doc, elements))
            if (all.TryAdd(e.Id.Value, e)) { set.Named.Add(e.Id.Value); queue.Enqueue(e); }
        if (follow == "none") return set;

        bool wide = follow != "run";
        XYZ direction = FeetVector(dxMm, dyMm, dzMm).Normalize();
        Dictionary<long, List<Element>>? fixedOn = wide ? FixedOn(doc) : null;
        List<(Element Element, XYZ Point)>? loose = follow == "context" ? Loose(doc) : null;
        var stays = new Dictionary<long, bool>(); // id of what stays, and whether it takes the move up by changing length

        void Take(Element e, List<long> why)
        {
            if (!all.TryAdd(e.Id.Value, e)) return;
            why.Add(e.Id.Value);
            queue.Enqueue(e);
        }

        while (queue.Count > 0 && all.Count <= limit)
        {
            Element e = queue.Dequeue();
            foreach (Element next in Neighbours(e))
            {
                if (all.ContainsKey(next.Id.Value)) continue;
                bool along = next is MEPCurve && RunsAlong(next, direction);
                bool take = wide
                    // Through junctions too. A straight piece along the move stays and changes length; equipment stays.
                    ? (next is MEPCurve ? !along : IsRunPiece(next))
                    // Up to the next junction: straight pieces, and fittings joined to at most two others.
                    : next is MEPCurve || (IsRunPiece(next) && Neighbours(next).Count <= 2);
                if (take) Take(next, set.Connected);
                else stays[next.Id.Value] = along;
            }
            if (fixedOn is not null && fixedOn.TryGetValue(e.Id.Value, out List<Element>? onIt))
                foreach (Element fixedOnIt in onIt) Take(fixedOnIt, set.Hosted);
            if (loose is not null && e is MEPCurve)
                foreach ((Element piece, XYZ point) in loose)
                    if (!all.ContainsKey(piece.Id.Value) && SitsOn(point, e)) Take(piece, set.Nearby);
        }

        // Something left behind at first may have been taken later through another way.
        foreach ((long id, bool along) in stays)
        {
            if (all.ContainsKey(id)) continue;
            (along ? set.Stretched : set.Strained).Add(id);
        }
        return set;
    }

    public EditStatus EditState(IReadOnlyList<ElementRef> elements) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        var status = new EditStatus { Shared = doc.IsWorkshared };
        if (!status.Shared) return status;
        int mine = 0;
        List<Element> all = HostElements(doc, elements);
        foreach (Element e in all)
        {
            string? workset = WorksetName(doc, e);
            if (workset is not null && !status.Worksets.Contains(workset)) status.Worksets.Add(workset);
            try
            {
                // Read from what the local copy knows: nothing is asked to, or taken from, the central model.
                CheckoutStatus checkout = WorksharingUtils.GetCheckoutStatus(doc, e.Id, out string owner);
                if (checkout == CheckoutStatus.OwnedByCurrentUser) mine++;
                if (checkout == CheckoutStatus.OwnedByOtherUser) status.Held.Add(new HeldElement(e.Id.Value, string.IsNullOrEmpty(owner) ? "another user" : owner));
                ModelUpdatesStatus updates = WorksharingUtils.GetModelUpdatesStatus(doc, e.Id);
                if (updates is ModelUpdatesStatus.UpdatedInCentral or ModelUpdatesStatus.DeletedInCentral) status.OutOfDate.Add(e.Id.Value);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e2)
            {
                Log.Error("lettura dello stato di condivisione", e2);
            }
        }
        status.AllBorrowedByMe = mine == all.Count;
        return status;
    });

    public void Move(IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        List<ElementId> ids = HostElements(doc, elements).Select(e => e.Id).ToList();
        Borrow(doc, ids, "uno spostamento");
        using var transaction = new Transaction(doc, "Clash-MCP: spostamento");
        transaction.Start();
        ElementTransformUtils.MoveElements(doc, ids, FeetVector(dxMm, dyMm, dzMm));
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException(doc.IsWorkshared
                ? "Revit did not accept the move. In a workshared model this happens when the move would also change elements that another user holds. The elements stay borrowed by the user until they synchronise."
                : "Revit did not accept the move.");
    });

    /// <summary>
    /// In a workshared model, asks the central model for the elements in the name of the person at the
    /// model. What the local copy knew may be old: only this answer says whether they are really free.
    /// </summary>
    static void Borrow(Document doc, List<ElementId> ids, string what)
    {
        if (!doc.IsWorkshared) return;
        ICollection<ElementId> borrowed;
        try
        {
            borrowed = WorksharingUtils.CheckoutElements(doc, ids);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException e2)
        {
            Log.Error("prestito degli elementi", e2);
            throw new InvalidOperationException("The elements could not be borrowed from the central model: " + e2.Message);
        }
        var got = new HashSet<long>(borrowed.Select(id => id.Value));
        List<long> refused = ids.Select(id => id.Value).Where(id => !got.Contains(id)).ToList();
        Log.Write($"prestito dal modello centrale per {what}: chiesti {ids.Count}, ottenuti {got.Count}");
        if (refused.Count > 0)
            throw new InvalidOperationException(
                $"Nothing was changed: the central model did not give {(refused.Count == 1 ? "element" : "elements")} {string.Join(", ", refused.Take(10))}, held by another user. " +
                "The others stay borrowed by the user until they synchronise.");
    }

    // ---- going over an obstacle ------------------------------------------

    /// <summary>The points of a jump: the piece runs P0-P1 and becomes P0-A, A-B, B-C, C-D, D-P1.</summary>
    internal sealed class Jump
    {
        /// <summary>The piece that stays before the jump: the new pieces are copies of it.</summary>
        public MEPCurve Piece = null!;
        /// <summary>With several pieces in line: the one that stays after the jump. Null when the jump is in one piece.</summary>
        public MEPCurve? Last;
        public List<ElementId> Removed = new();
        public List<ElementId> Carried = new();
        public XYZ P0 = null!, P1 = null!, A = null!, B = null!, C = null!, D = null!, Aside = null!;
        public BypassPlan Plan = new();
    }

    /// <summary>More pieces than this in one line are not taken into a jump.</summary>
    const int MostPiecesInLine = 8;

    /// <summary>
    /// The straight piece that goes on in the same line beyond this end of the piece: joined to it directly
    /// or through one coupling, of the same type and size. Null at a bend, a junction or a free end.
    /// </summary>
    static (MEPCurve Piece, XYZ Far, List<Element> Between)? InLine(MEPCurve piece, XYZ end, XYZ outward)
    {
        List<Connector> joined = JoinedAt(piece, end);
        if (joined.Count != 1) return null;
        var between = new List<Element>();
        Element next = joined[0].Owner;
        if (next is FamilyInstance coupling)
        {
            if (!IsRunPiece(coupling)) return null;
            List<Connector> ends = EndConnectors(coupling).ToList();
            if (ends.Count != 2) return null;
            Connector? leaving = ends.FirstOrDefault(c => !JoinedTo(c, piece));
            if (leaving is null) return null;
            Element? beyond = null;
            foreach (Connector c in leaving.AllRefs)
                if (c.ConnectorType == ConnectorType.End && c.Owner is MEPCurve && c.Owner.Id.Value != piece.Id.Value)
                {
                    beyond = c.Owner;
                    break;
                }
            if (beyond is null) return null;
            between.Add(coupling);
            next = beyond;
        }
        if (next is not MEPCurve other || other.GetType() != piece.GetType() || other.GetTypeId().Value != piece.GetTypeId().Value) return null;
        if (Math.Abs((SizeMm(other) ?? 0) - (SizeMm(piece) ?? 0)) > 0.5) return null;
        if (Ends(other) is not (XYZ a, XYZ b)) return null;
        // In the same line: both its ends on the axis of the piece, and it goes away from it.
        double Along(XYZ p) => p.Subtract(end).DotProduct(outward);
        bool OnAxis(XYZ p) => p.Subtract(end).Subtract(outward.Multiply(Along(p))).GetLength() < 0.01;
        if (!OnAxis(a) || !OnAxis(b)) return null;
        XYZ far = Along(a) > Along(b) ? a : b;
        if (Along(far) < 0.01) return null;
        return (other, far, between);
    }

    /// <summary>Moves one end of a straight piece and leaves the other where it is, without turning the piece round.</summary>
    static void CutBack(MEPCurve piece, XYZ stays, XYZ cut)
    {
        var location = (LocationCurve)piece.Location;
        XYZ start = location.Curve.GetEndPoint(0), end = location.Curve.GetEndPoint(1);
        location.Curve = start.DistanceTo(stays) <= end.DistanceTo(stays) ? Line.CreateBound(stays, cut) : Line.CreateBound(cut, stays);
    }

    /// <summary>For a buried piece: its network and the depth of the raised part below the ground.</summary>
    static void CoverOf(Document doc, Jump jump, BuriedSettings settings)
    {
        MEPCurve piece = jump.Piece;
        if (settings.MinCoverMm.Count == 0 || !InNames(piece.Category, NameSet(settings.Categories))) return;
        if (!string.IsNullOrWhiteSpace(settings.FilterParameter) &&
            ParamText(doc, piece, settings.FilterParameter!)?.Contains(settings.FilterContains ?? "", StringComparison.OrdinalIgnoreCase) != true) return;
        ModelPart? host = Parts(doc, false).FirstOrDefault(p => p.IsHost);
        if (host is null) return;
        ElementInfo info = Info(host, piece, false);
        jump.Plan.Network = ParamText(doc, piece, settings.NetworkParameter) ?? info.System ?? info.Category;

        double top = (Length(piece, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER) ?? Length(piece, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM)
                   ?? Length(piece, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM) ?? Length(piece, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)
                   ?? Length(piece, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) ?? Length(piece, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM)
                   ?? Length(piece, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) ?? 0) / 2;
        XYZ middle = jump.B.Add(jump.C).Multiply(0.5);
        if (settings.Ground == "elevation")
        {
            if (settings.GroundElevationMm is double level)
                jump.Plan.CoverMm = Math.Round((level / FeetToMm - Math.Max(jump.B.Z, jump.C.Z) - top) * FeetToMm);
            return;
        }
        GroundFinder? ground = GroundFinder.For(doc, settings, jump.Plan.Warnings);
        double? least = null;
        if (ground is not null)
            foreach (XYZ at in new[] { jump.B, middle, jump.C })
                if (ground.Above(new XYZ(at.X, at.Y, at.Z + top)) is double up && (least is null || up < least)) least = up;
        if (least is not null) jump.Plan.CoverMm = Math.Round(least.Value * FeetToMm);
        else jump.Plan.Warnings.Add("The depth of the raised part below the ground could not be measured: no ground was found above it.");
    }

    const double JoinedWithin = 0.005; // feet: two connectors closer than this are at the same point

    internal static IEnumerable<Connector> EndConnectors(Element e)
    {
        ConnectorSet? set = ConnectorsOf(e);
        if (set is null) yield break;
        foreach (Connector c in set)
            if (c.ConnectorType == ConnectorType.End) yield return c;
    }

    internal static Connector EndAt(Element e, XYZ point) =>
        EndConnectors(e).OrderBy(c => c.Origin.DistanceTo(point)).FirstOrDefault()
        ?? throw new InvalidOperationException($"Element {e.Id.Value} has no end to join.");

    /// <summary>The connectors of other elements joined to the end of the piece at this point.</summary>
    static List<Connector> JoinedAt(MEPCurve piece, XYZ point)
    {
        var joined = new List<Connector>();
        foreach (Connector end in EndConnectors(piece).Where(c => c.Origin.DistanceTo(point) < JoinedWithin))
            foreach (Connector other in end.AllRefs)
                if (other.Owner is Element owner && owner.Id.Value != piece.Id.Value && other.ConnectorType == ConnectorType.End)
                    joined.Add(other);
        return joined;
    }

    /// <summary>The least straight piece left between two fittings, so that the run stays one piece after the other.</summary>
    const double MinStraightMm = 50;

    /// <summary>How much of each straight piece the fitting takes at the four bends of a jump, in feet.</summary>
    sealed record Bends(double A, double B, double C, double D);

    /// <summary>
    /// Measures the fittings of this piece for the bends of a jump: copies of the piece are laid out far
    /// from the model, joined with fittings, measured, and the change is undone. The fittings depend on the
    /// type, the size, the angle and the direction of the bend: a tray bending up takes another fitting
    /// than one bending down. Needs no open change.
    /// </summary>
    static Bends MeasureBends(Document doc, MEPCurve piece, XYZ p0, XYZ along, XYZ side, double angleDeg)
    {
        double angle = Math.Min(angleDeg, 90) * Math.PI / 180;
        XYZ up = along.Multiply(Math.Cos(angle)).Add(side.Multiply(Math.Sin(angle))).Normalize();
        XYZ down = along.Multiply(Math.Cos(angle)).Subtract(side.Multiply(Math.Sin(angle))).Normalize();
        double leg = Math.Max(20 * (SizeMm(piece) ?? 100), 2000) / FeetToMm;
        XYZ k1 = p0.Add(side.Multiply(-6 * leg)); // away from the piece and from what is around it
        XYZ k2 = k1.Add(up.Multiply(leg));
        XYZ k3 = k1.Add(along.Multiply(4 * leg));
        XYZ k4 = k3.Add(down.Multiply(leg));
        using var transaction = new Transaction(doc, "Clash-MCP: misura dei raccordi");
        try
        {
            transaction.Start();
            MEPCurve Leg(XYZ a, XYZ b)
            {
                ElementId id = ElementTransformUtils.CopyElement(doc, piece.Id, k1.Subtract(p0)).First();
                var copy = (MEPCurve)doc.GetElement(id);
                ((LocationCurve)copy.Location).Curve = Line.CreateBound(a, b);
                return copy;
            }
            MEPCurve a0 = Leg(k1.Subtract(along.Multiply(leg)), k1), a1 = Leg(k1, k2), a2 = Leg(k2, k2.Add(along.Multiply(leg)));
            MEPCurve b0 = Leg(k3.Subtract(along.Multiply(leg)), k3), b1 = Leg(k3, k4), b2 = Leg(k4, k4.Add(along.Multiply(leg)));
            doc.Regenerate();
            double Reach(MEPCurve one, MEPCurve two, XYZ at)
            {
                FamilyInstance fitting = doc.Create.NewElbowFitting(EndAt(one, at), EndAt(two, at));
                doc.Regenerate();
                double most = 0;
                foreach (Connector c in EndConnectors(fitting)) most = Math.Max(most, c.Origin.DistanceTo(at));
                return most;
            }
            return new Bends(Reach(a0, a1, k1), Reach(a1, a2, k2), Reach(b0, b1, k3), Reach(b1, b2, k4));
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            Log.Error("misura dei raccordi", e);
            throw new InvalidOperationException(
                $"The fittings for a bend of {angleDeg:0}° could not be placed on this piece ({e.Message}): its type has no fitting for that bend, so the jump cannot be built. Try another angle, or move the run instead.");
        }
        finally
        {
            if (transaction.HasStarted()) transaction.RollBack();
        }
    }

    /// <summary>Half the width and half the height of a straight piece, in feet; the radius twice for a round one.</summary>
    static (double Width, double Height) HalfSides(Element e)
    {
        double? round = Length(e, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER) ?? Length(e, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM)
                     ?? Length(e, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM) ?? Length(e, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)
                     ?? Length(e, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
        double width = round ?? Length(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) ?? Length(e, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM) ?? 0;
        double height = round ?? Length(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) ?? Length(e, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) ?? 0;
        return (width / 2, height / 2);
    }

    /// <summary>
    /// The offset that gets the piece past the obstacles on one side: from the axis to the farthest face
    /// of the obstacles on that side, plus half the piece and the distance to keep, to the next 10 mm.
    /// </summary>
    static XYZ Toward(MEPCurve piece, XYZ p0, XYZ along, string direction, List<XYZ> corners, double clearanceMm)
    {
        if (Math.Abs(along.Z) > 0.9) throw new ArgumentException("A vertical piece has no over, under, left or right: give the offset with dxMm and dyMm.");
        XYZ left = XYZ.BasisZ.CrossProduct(along).Normalize();
        XYZ d = direction switch
        {
            "over" => XYZ.BasisZ,
            "under" => XYZ.BasisZ.Multiply(-1),
            "left" => left,
            "right" => left.Multiply(-1),
            _ => throw new ArgumentException("direction must be over, under, left or right."),
        };
        d = d.Subtract(along.Multiply(d.DotProduct(along))).Normalize(); // across a sloped piece too
        double reach = corners.Max(c => c.Subtract(p0).DotProduct(d));
        (double halfWidth, double halfHeight) = HalfSides(piece);
        double offset = Math.Max(reach, 0) + (direction is "over" or "under" ? halfHeight : halfWidth) + clearanceMm / FeetToMm;
        return d.Multiply(Math.Ceiling(offset * FeetToMm / 10) * 10 / FeetToMm);
    }

    internal static Jump JumpOf(Document doc, BypassRequest r)
    {
        Element e = HostElement(doc, new ElementRef("", r.Id));
        string kind = e is Autodesk.Revit.DB.Electrical.CableTray ? "cableTray"
                    : e is Autodesk.Revit.DB.Electrical.Conduit ? "conduit"
                    : e is Autodesk.Revit.DB.Plumbing.Pipe ? "pipe"
                    : e is Autodesk.Revit.DB.Mechanical.Duct ? "duct"
                    : throw new ArgumentException("Only a straight cable tray, conduit, pipe or duct can jump over an obstacle. Give the id of the straight piece, not of a fitting.");
        var piece = (MEPCurve)e;
        if (Ends(piece) is not (XYZ p0, XYZ p1)) throw new ArgumentException("This piece has no straight line.");

        List<ModelPart> parts = Parts(doc, true);
        var corners = new List<XYZ>();
        foreach (ElementRef o in r.MoreObstacles.Prepend(r.Obstacle))
        {
            ModelPart? part = parts.FirstOrDefault(p => string.Equals(p.Name, o.Document, StringComparison.OrdinalIgnoreCase));
            Element? obstacle = part?.Doc.GetElement(new ElementId(o.Id));
            Box box = obstacle is null ? Box.Empty : Box.Of(obstacle.get_BoundingBox(null), part!.IsHost ? null : part.ToHost);
            if (box.IsEmpty) throw new KeyNotFoundException($"The obstacle {o.Id} is not in the model, or has no shape.");
            foreach (double x in new[] { box.MinX, box.MaxX })
                foreach (double y in new[] { box.MinY, box.MaxY })
                    foreach (double z in new[] { box.MinZ, box.MaxZ })
                        corners.Add(new XYZ(x, y, z));
        }

        double length = p0.DistanceTo(p1);
        XYZ along = p1.Subtract(p0).Normalize();
        XYZ asked = r.Direction is string direction ? Toward(piece, p0, along, direction, corners, r.ClearanceMm ?? 0) : FeetVector(r.DxMm, r.DyMm, r.DzMm);
        XYZ aside = asked.Subtract(along.Multiply(asked.DotProduct(along))); // only what is across the piece
        double rise = aside.GetLength();
        if (rise < 10 / FeetToMm) throw new ArgumentException("The offset must be across the piece, not along it.");

        double from = double.MaxValue, to = double.MinValue;
        foreach (XYZ corner in corners)
        {
            double t = corner.Subtract(p0).DotProduct(along);
            from = Math.Min(from, t);
            to = Math.Max(to, t);
        }
        if (to < 0 || from > length) throw new ArgumentException("The obstacles are not beside this piece: they lie beyond one of its ends. Give the straight piece that passes by them.");

        // The fittings take part of each straight piece: the offset and the raised part must leave a
        // straight piece between them, or the modelling program drops the ramps and the run falls apart.
        XYZ side = aside.Normalize();
        Bends bends = MeasureBends(doc, piece, p0, along, side, r.AngleDeg);
        double straight = MinStraightMm / FeetToMm;
        double sin = r.AngleDeg >= 89.5 ? 1 : Math.Sin(r.AngleDeg * Math.PI / 180);
        double minRise = Math.Ceiling((Math.Max(bends.A + bends.B, bends.C + bends.D) + straight) * sin * FeetToMm / 10) * 10 / FeetToMm;
        double? requested = null;
        if (rise < minRise - 1e-9)
        {
            requested = rise;
            rise = minRise;
            aside = side.Multiply(rise);
        }
        double margin = r.MarginMm / FeetToMm;
        double needTop = bends.B + bends.C + straight;
        bool longer = false;
        if (to - from + 2 * margin < needTop)
        {
            margin = Math.Ceiling((needTop - (to - from)) / 2 * FeetToMm / 10) * 10 / FeetToMm;
            longer = true;
        }
        double ramp = r.AngleDeg >= 89.5 ? 0 : rise / Math.Tan(r.AngleDeg * Math.PI / 180);
        double topFrom = from - margin, topTo = to + margin;
        double leaves = topFrom - ramp, returns = topTo + ramp;
        // What must stay of the line at each end: the fitting, and a straight piece before it.
        double roomStart = bends.A + straight, roomEnd = bends.D + straight;

        // When the jump does not fit in the piece, the pieces that go on in the same line are taken in.
        // Everything is measured along the piece asked for, from its start: lo and hi are the ends of the line.
        var pieces = new List<MEPCurve> { piece };
        var couplings = new List<Element>();
        double lo = 0, hi = length;
        XYZ q0 = p0, q1 = p1;
        while (returns > hi - roomEnd && pieces.Count < MostPiecesInLine && InLine(pieces[^1], q1, along) is { } after)
        {
            pieces.Add(after.Piece);
            couplings.AddRange(after.Between);
            q1 = after.Far;
            hi = q1.Subtract(p0).DotProduct(along);
        }
        XYZ back = along.Multiply(-1);
        while (leaves < lo + roomStart && pieces.Count < MostPiecesInLine && InLine(pieces[0], q0, back) is { } before)
        {
            pieces.Insert(0, before.Piece);
            couplings.AddRange(before.Between);
            q0 = before.Far;
            lo = q0.Subtract(p0).DotProduct(along);
        }
        if (leaves < lo + roomStart || returns > hi - roomEnd)
            throw new InvalidOperationException(
                $"The jump does not fit: it would leave the line {(leaves - lo) * FeetToMm:0} mm from its start and come back at {(returns - lo) * FeetToMm:0} mm, on a line {(hi - lo) * FeetToMm:0} mm long ({pieces.Count} {(pieces.Count == 1 ? "piece" : "pieces in line")}) of which {roomStart * FeetToMm:0} mm must stay at the start and {roomEnd * FeetToMm:0} mm at the end, for the fittings. " +
                "No other piece of the same type and size goes on in the same line. Use a steeper angle or a smaller margin, or move the run instead.");

        XYZ At(double t) => p0.Add(along.Multiply(t));
        MEPCurve first = pieces[0];
        var jump = new Jump
        {
            Piece = first, Last = pieces.Count > 1 ? pieces[^1] : null, P0 = q0, P1 = q1, Aside = aside,
            A = At(leaves), B = At(topFrom).Add(aside), C = At(topTo).Add(aside), D = At(returns),
        };
        jump.Plan = new BypassPlan
        {
            Kind = kind, Direction = r.Direction,
            LengthMm = Math.Round((hi - lo) * FeetToMm), RiseMm = Math.Round(rise * FeetToMm),
            RequestedRiseMm = requested is double was ? Math.Round(was * FeetToMm) : null, MinRiseMm = Math.Round(minRise * FeetToMm),
            FittingMm = Math.Round(new[] { bends.A, bends.B, bends.C, bends.D }.Max() * FeetToMm), MarginMm = Math.Round(margin * FeetToMm),
            LeavesAtMm = Math.Round((leaves - lo) * FeetToMm), ReturnsAtMm = Math.Round((returns - lo) * FeetToMm), TopLengthMm = Math.Round((topTo - topFrom) * FeetToMm),
            Pieces = pieces.Select(p => p.Id.Value).ToList(),
        };
        // Deleted: the couplings between the pieces, and the pieces that lie whole between the first and the last.
        List<MEPCurve> inside = pieces.Count > 2 ? pieces.GetRange(1, pieces.Count - 2) : new List<MEPCurve>();
        jump.Removed = couplings.Select(c => c.Id).Concat(inside.Select(p => p.Id)).ToList();
        jump.Plan.Removed = jump.Removed.Select(id => id.Value).ToList();
        jump.Plan.Replaced = jump.Plan.Pieces.Concat(jump.Plan.Removed).ToList();
        jump.Plan.Touched.AddRange(jump.Plan.Replaced);
        if (jump.Last is null)
            foreach (Connector other in JoinedAt(piece, p1))
                if (!jump.Plan.Touched.Contains(other.Owner.Id.Value)) jump.Plan.Touched.Add(other.Owner.Id.Value);

        // What is fixed on the pieces, or merely sits on them, where the line is raised.
        var insideIds = inside.Select(p => p.Id.Value).ToHashSet();
        var seen = new HashSet<long>();
        void Place(Element on, bool fixedOnDeleted)
        {
            if ((on.Location as LocationPoint)?.Point is not XYZ point || !seen.Add(on.Id.Value)) return;
            double t = point.Subtract(p0).DotProduct(along);
            if (fixedOnDeleted) jump.Plan.Lost.Add(on.Id.Value);
            else if (t >= topFrom && t <= topTo) { jump.Plan.Carried.Add(on.Id.Value); jump.Carried.Add(on.Id); }
            else if (t > leaves && t < returns) jump.Plan.ByHand.Add(on.Id.Value);
        }
        Dictionary<long, List<Element>> fixedOn = FixedOn(doc);
        foreach (MEPCurve one in pieces)
            if (fixedOn.TryGetValue(one.Id.Value, out List<Element>? onIt))
                foreach (Element on in onIt) Place(on, insideIds.Contains(one.Id.Value));
        foreach ((Element loose, XYZ point) in Loose(doc))
            if (pieces.Any(one => SitsOn(point, one))) Place(loose, false);
        jump.Plan.Touched.AddRange(jump.Plan.Carried);

        if (requested is double wanted)
            jump.Plan.Warnings.Add($"The offset asked for, {wanted * FeetToMm:0} mm, leaves no straight piece between the fittings of the ramps: it was raised to {rise * FeetToMm:0} mm, the least that keeps the run joined with these fittings.");
        if (longer)
            jump.Plan.Warnings.Add($"The raised part was made longer, {margin * FeetToMm:0} mm before and after the obstacle, so that its two fittings fit.");
        if (kind is "pipe" or "duct")
            jump.Plan.Warnings.Add("Insulation and lining are not put on the new pieces and fittings: they are added by hand.");
        if (jump.Plan.Lost.Count > 0)
            jump.Plan.Warnings.Add($"{jump.Plan.Lost.Count} elements are fixed on a piece that is deleted: the modelling program deletes them with it.");
        if (r.Buried is BuriedSettings buried) CoverOf(doc, jump, buried);
        return jump;
    }

    /// <summary>
    /// A new straight piece between two points, made as a copy of the piece: same type, same size and
    /// same parameters. The copy is made aside, so that it never lies on the original.
    /// </summary>
    static MEPCurve CopyAs(Document doc, Jump jump, XYZ from, XYZ to)
    {
        ElementId id = ElementTransformUtils.CopyElement(doc, jump.Piece.Id, jump.Aside).First();
        var copy = (MEPCurve)doc.GetElement(id);
        ((LocationCurve)copy.Location).Curve = Line.CreateBound(from, to);
        return copy;
    }

    public BypassPlan TryBypass(BypassRequest request, TestDefinition test, SearchOptions options) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        Jump jump = JumpOf(doc, request);
        var run = new Run { Doc = doc, Parts = Parts(doc, test.IncludeLinks), Test = test, Options = options };
        if (!InNames(jump.Piece.Category, run.AllNames)) throw new ArgumentException("This piece is not in the categories of this test.");
        PrepareSwitches(run); // opens families: must come before any transaction

        // Only new pieces are made, and the change is undone: the piece itself is not touched, so in a
        // workshared model nothing is borrowed from the central model.
        var ids = new HashSet<long>();
        using var transaction = new Transaction(doc, "Clash-MCP: prova di scavallo");
        try
        {
            transaction.Start();
            SwitchOff(run, transaction);
            foreach ((XYZ from, XYZ to) in new[] { (jump.A, jump.B), (jump.B, jump.C), (jump.C, jump.D) })
                ids.Add(CopyAs(doc, jump, from, to).Id.Value);
            doc.Regenerate();
            Pairs(run, Items(run, run.NamesA, run.IsClearance), Items(run, run.NamesB, false), item => item.Model.IsHost && ids.Contains(item.Id));
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException e)
        {
            Log.Error("prova di scavallo", e);
            throw new InvalidOperationException("Revit could not lay out the jump: " + e.Message);
        }
        finally
        {
            if (transaction.HasStarted()) transaction.RollBack();
        }
        jump.Plan.Temporary = ids.ToList();
        jump.Plan.Clashes = run.Result.Clashes;
        jump.Plan.Warnings.AddRange(run.Result.Warnings);
        jump.Plan.Warnings.Add("The trial checks the new straight pieces, not the fittings that will join them.");
        return jump.Plan;
    });

    public BypassResult Bypass(BypassRequest request) => _bridge.Run(app => BuildBypass(ActiveDoc(app), request));

    internal static BypassResult BuildBypass(Document doc, BypassRequest request)
    {
        Jump jump = JumpOf(doc, request);
        MEPCurve piece = jump.Piece;
        Borrow(doc, jump.Plan.Touched.Select(id => new ElementId(id)).ToList(), "uno scavallo");

        var result = new BypassResult();
        var segments = new List<MEPCurve>();
        var fittings = new List<FamilyInstance>();
        MEPCurve? tail = null;
        using var transaction = new Transaction(doc, "Clash-MCP: scavallo");
        transaction.Start();
        try
        {
            MEPCurve up = CopyAs(doc, jump, jump.A, jump.B), top = CopyAs(doc, jump, jump.B, jump.C), down = CopyAs(doc, jump, jump.C, jump.D);
            segments.AddRange(new[] { up, top, down });
            if (jump.Last is MEPCurve last)
            {
                // Several pieces in line: the first and the last stay and are cut back, with what is joined
                // to their outer ends; what lies between them goes.
                if (jump.Removed.Count > 0) doc.Delete(jump.Removed);
                CutBack(piece, jump.P0, jump.A);
                CutBack(last, jump.P1, jump.D);
                tail = last;
                doc.Regenerate();
            }
            else
            {
                // What is joined to the far end goes to the last new piece, which takes the place of that end.
                List<Connector> beyond = JoinedAt(piece, jump.P1);
                Connector farEnd = EndAt(piece, jump.P1);
                foreach (Connector other in beyond) farEnd.DisconnectFrom(other);
                CutBack(piece, jump.P0, jump.A);
                tail = CopyAs(doc, jump, jump.D, jump.P1);
                segments.Add(tail);
                doc.Regenerate();
                foreach (Connector other in beyond) EndAt(tail, jump.P1).ConnectTo(other);
            }

            foreach ((MEPCurve one, MEPCurve two, XYZ at) in new[] { (piece, up, jump.A), (up, top, jump.B), (top, down, jump.C), (down, tail, jump.D) })
                fittings.Add(doc.Create.NewElbowFitting(EndAt(one, at), EndAt(two, at)));
            doc.Regenerate();

            // The run must still be one: every straight piece there, every fitting joined on both sides.
            List<ElementId> pieceIds = segments.Select(x => x.Id).Append(piece.Id).ToList();
            if (pieceIds.Any(id => doc.GetElement(id) is not MEPCurve) || fittings.Any(x => EndConnectors(x).Any(c => !c.IsConnected)))
                throw new InvalidOperationException("the jump would not stay joined: a straight piece was swallowed by the fittings.");

            string kind = jump.Plan.Kind;
            var copied = new List<string>();
            foreach (Element made in segments.Cast<Element>().Concat(fittings))
                Keep(doc, piece, made, kind, copied, result.NotCopied);
            result.Copied = copied.Distinct().ToList();
            var onPiece = new HashSet<string>();
            foreach (Parameter p in piece.Parameters)
                if (p.Definition?.Name is string name && KeptParameters.Find(kind, name, StudioNames.Current) is string kept) onPiece.Add(kept);
            result.Absent = KeptParameters.Names(kind, StudioNames.Current).Where(n => n != "Workset" && !onPiece.Contains(n)).ToList();

            // What was on the raised part goes with it. Something fixed on a face may not let itself be moved.
            foreach (ElementId id in jump.Carried)
            {
                try
                {
                    if (doc.GetElement(id) is null) { result.NotCarried.Add(id.Value); continue; }
                    ElementTransformUtils.MoveElement(doc, id, jump.Aside);
                    result.Carried.Add(id.Value);
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException e2)
                {
                    Log.Error($"spostamento dell'elemento {id.Value} sul tratto scostato", e2);
                    result.NotCarried.Add(id.Value);
                }
            }
            result.Removed = jump.Plan.Removed;
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            transaction.RollBack();
            Log.Error("scavallo", e);
            throw new InvalidOperationException(
                "Revit could not build the jump, and nothing was changed: " + e.Message +
                " This happens when the type of the tray or conduit has no fitting for this bend, or when the pieces are too short for the fittings.");
        }
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit did not accept the jump, and nothing was changed.");
        result.Segments = segments.Select(s => s.Id.Value).ToList();
        result.Fittings = fittings.Select(f => f.Id.Value).ToList();
        // To undo: the new pieces, the fittings and the last piece go, the first piece runs again from P0 to P1.
        result.Undo = new UndoData
        {
            Kind = "bypass", Piece = piece.Id.Value, Tail = tail!.Id.Value,
            Remove = result.Segments.Concat(result.Fittings).Append(tail.Id.Value).Distinct().ToList(),
            Stays = Xyz(jump.P0), End = Xyz(jump.P1), Carried = result.Carried.ToList(), Aside = Xyz(jump.Aside),
        };
        Log.Write($"scavallo: {result.Segments.Count} tratti e {result.Fittings.Count} raccordi nuovi, {result.Copied.Count} parametri mantenuti, {result.NotCopied.Count} non scritti");
        return result;
    }

    /// <summary>Gives a new element the workset and the parameters to keep of the piece it is joined to.</summary>
    static void Keep(Document doc, Element source, Element made, string kind, List<string> copied, List<string> notCopied)
    {
        if (doc.IsWorkshared)
        {
            Parameter? from = source.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM), to = made.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
            if (from is not null && to is { IsReadOnly: false })
            {
                if (to.AsInteger() != from.AsInteger()) to.Set(from.AsInteger());
                copied.Add("Workset");
            }
            else notCopied.Add($"Workset → {made.Id.Value}");
        }
        foreach (Parameter p in source.Parameters)
        {
            if (p.Definition?.Name is not string name || KeptParameters.Find(kind, name, StudioNames.Current) is null) continue;
            Parameter? q = made.LookupParameter(name);
            if (q is null || q.IsReadOnly || q.StorageType != p.StorageType)
            {
                notCopied.Add($"{name} → {made.Id.Value}");
                continue;
            }
            switch (p.StorageType)
            {
                case StorageType.String: q.Set(p.AsString() ?? ""); break;
                case StorageType.Integer: q.Set(p.AsInteger()); break;
                case StorageType.Double: q.Set(p.AsDouble()); break;
                case StorageType.ElementId: q.Set(p.AsElementId()); break;
                default: continue;
            }
            copied.Add(name);
        }
    }

    // ---- changing type or size ---------------------------------------------

    public List<TypeInfo> ListTypes(string category, string? nameContains) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        HashSet<string> names = NameSet(new[] { category });
        var counts = new Dictionary<long, int>();
        foreach (Element e in ElementsOf(doc, names))
        {
            long type = e.GetTypeId().Value;
            counts[type] = counts.GetValueOrDefault(type) + 1;
        }
        var types = new List<TypeInfo>();
        foreach (ElementType t in new FilteredElementCollector(doc).OfClass(typeof(ElementType)).Cast<ElementType>())
        {
            if (!InNames(t.Category, names)) continue;
            var info = new TypeInfo
            {
                Id = t.Id.Value, Category = t.Category?.Name ?? "", CategoryCode = CodeOf(t.Category) ?? "",
                Family = t.FamilyName ?? "", Name = t.Name, Count = counts.GetValueOrDefault(t.Id.Value),
            };
            if (nameContains is null || info.Label().Contains(nameContains, StringComparison.OrdinalIgnoreCase)) types.Add(info);
        }
        if (types.Count == 0 && !doc.Settings.Categories.Cast<Category>().Any(c => InNames(c, names)))
            throw new ArgumentException($"No category '{category}' in the model: see describe_model for the names.");
        return types.OrderBy(t => t.Family, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    });

    /// <summary>The elements of a change: the ids, or all those of the type of one element, on a level if given.</summary>
    static List<Element> ToReplace(Document doc, ReplaceRequest r, int limit)
    {
        List<Element> elements = Choose(doc, r.Ids, r.SameTypeAs, r.Level, limit);
        long? category = elements[0].Category?.Id.Value;
        if (elements.Any(e => e.Category?.Id.Value != category))
            throw new ArgumentException("The elements are of different categories: a type belongs to one category, change them separately.");
        return elements;
    }

    /// <summary>The elements named by ids, or all those of the type of one element, on a level if given.</summary>
    static List<Element> Choose(Document doc, List<long> ids, long? sameTypeAs, string? level, int limit)
    {
        var r = new { Ids = ids, SameTypeAs = sameTypeAs, Level = level };
        List<Element> elements;
        if (r.SameTypeAs is long one)
        {
            Element sample = HostElement(doc, new ElementRef("", one));
            long type = sample.GetTypeId().Value;
            if (sample.Category is null) throw new ArgumentException($"Element {one} has no category.");
            elements = new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(new ElementCategoryFilter(sample.Category.Id))
                .Where(e => e.GetTypeId().Value == type)
                .Where(e => r.Level is null || string.Equals(LevelName(doc, e), r.Level, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (elements.Count == 0) throw new KeyNotFoundException($"No element of that type{(r.Level is null ? "" : $" on level '{r.Level}'")}.");
        }
        else elements = HostElements(doc, r.Ids.Select(id => new ElementRef("", id)).ToList());
        if (elements.Count > limit) throw new ArgumentException($"{elements.Count} elements: more than {limit}. Change them in smaller groups, for example one level at a time.");
        if (doc.IsReadOnly) throw new InvalidOperationException("The model is read-only.");
        return elements;
    }

    /// <summary>The size parameters of a straight piece, by what the request gives.</summary>
    static List<(BuiltInParameter Parameter, double Mm)> SizeOf(MEPCurve piece, ReplaceRequest r)
    {
        var sizes = new List<(BuiltInParameter, double)>();
        void Add(BuiltInParameter bip, double? mm)
        {
            if (mm is double value) sizes.Add((bip, value));
        }
        switch (piece)
        {
            case Autodesk.Revit.DB.Electrical.CableTray:
                Add(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM, r.WidthMm); Add(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM, r.HeightMm);
                if (r.DiameterMm is not null) throw new ArgumentException("A cable tray has width and height, not a diameter.");
                break;
            case Autodesk.Revit.DB.Electrical.Conduit:
                Add(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM, r.DiameterMm);
                if (r.WidthMm is not null || r.HeightMm is not null) throw new ArgumentException("A conduit has a diameter, not width and height.");
                break;
            case Autodesk.Revit.DB.Plumbing.Pipe:
                Add(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM, r.DiameterMm);
                if (r.WidthMm is not null || r.HeightMm is not null) throw new ArgumentException("A pipe has a diameter, not width and height.");
                break;
            default:
                Add(BuiltInParameter.RBS_CURVE_WIDTH_PARAM, r.WidthMm); Add(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, r.HeightMm); Add(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, r.DiameterMm);
                break;
        }
        return sizes;
    }

    static readonly HashSet<BuiltInParameter> SizeParameters = new()
    {
        BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM,
        BuiltInParameter.RBS_PIPE_DIAMETER_PARAM, BuiltInParameter.RBS_CURVE_WIDTH_PARAM, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM,
    };

    /// <summary>A parameter value kept aside before a change, to be written back.</summary>
    sealed record Kept(string Name, StorageType Storage, string? Text, int Integer, double Number, ElementId? Id)
    {
        public bool SameAs(Parameter p) => p.StorageType == Storage && Storage switch
        {
            StorageType.String => (p.AsString() ?? "") == (Text ?? ""),
            StorageType.Integer => p.AsInteger() == Integer,
            StorageType.Double => Math.Abs(p.AsDouble() - Number) < 1e-9,
            StorageType.ElementId => p.AsElementId()?.Value == Id?.Value,
            _ => true,
        };

        public void WriteTo(Parameter p)
        {
            switch (Storage)
            {
                case StorageType.String: p.Set(Text ?? ""); break;
                case StorageType.Integer: p.Set(Integer); break;
                case StorageType.Double: p.Set(Number); break;
                case StorageType.ElementId: if (Id is not null) p.Set(Id); break;
            }
        }
    }

    /// <summary>
    /// The values the person wrote on the element: its own parameters (project, shared, family), not those
    /// of the program, which follow the type; and the workset.
    /// </summary>
    static List<Kept> KeepValues(Element e)
    {
        var kept = new List<Kept>();
        foreach (Parameter p in e.Parameters)
        {
            if (p.Definition?.Name is not string name || !p.HasValue || p.IsReadOnly) continue;
            bool own = p.Definition is not InternalDefinition d || d.BuiltInParameter == BuiltInParameter.INVALID;
            bool workset = p.Definition is InternalDefinition w && w.BuiltInParameter == BuiltInParameter.ELEM_PARTITION_PARAM;
            if (!own && !workset) continue;
            if (p.StorageType == StorageType.String && string.IsNullOrEmpty(p.AsString())) continue;
            kept.Add(new Kept(name, p.StorageType, p.StorageType == StorageType.String ? p.AsString() : null,
                p.StorageType == StorageType.Integer ? p.AsInteger() : 0, p.StorageType == StorageType.Double ? p.AsDouble() : 0,
                p.StorageType == StorageType.ElementId ? p.AsElementId() : null));
        }
        return kept;
    }

    /// <summary>The elements the connectors of this one are joined to.</summary>
    static HashSet<long> JoinedOwners(Element e)
    {
        var owners = new HashSet<long>();
        ConnectorSet? set = ConnectorsOf(e);
        if (set is null) return owners;
        foreach (Connector c in set)
        {
            if (!c.IsConnected) continue;
            foreach (Connector other in c.AllRefs)
                if (other.Owner is Element owner && owner.Id.Value != e.Id.Value && other.ConnectorType == ConnectorType.End) owners.Add(owner.Id.Value);
        }
        return owners;
    }

    /// <summary>
    /// Changes the type and the size of the elements, then writes back what the change emptied. With a
    /// family of another category each element is placed again. Used by the trial, inside a change that
    /// is undone, by the real change and by the self-test.
    /// </summary>
    internal static void ChangeAll(Document doc, List<Element> elements, ReplaceRequest r, ReplaceResult result)
    {
        var before = new Dictionary<long, (List<Kept> Values, HashSet<long> Joined)>();
        foreach (Element e in elements) before[e.Id.Value] = (KeepValues(e), JoinedOwners(e));
        ElementId? type = r.TypeId is long t ? new ElementId(t) : null;
        Element? target = type is null ? null : doc.GetElement(type);
        bool newFamily = target is FamilySymbol other && elements.Count > 0 && other.Category?.Id.Value != elements[0].Category?.Id.Value;
        var after = new List<(long Old, Element Now)>(); // where the values are written back
        var undo = new List<ReplaceUndoItem>();
        foreach (Element e in elements)
        {
            long old = e.Id.Value;
            var item = new ReplaceUndoItem { Id = old, TypeId = e.GetTypeId().Value };
            if (r.ChangesSize && e is MEPCurve sized)
                foreach ((BuiltInParameter bip, _) in SizeOf(sized, r))
                    if (sized.get_Parameter(bip) is Parameter now) item.Sizes.Add(new SizeValue { Parameter = (int)bip, Value = now.AsDouble() });
            try
            {
                if (newFamily)
                {
                    Element made = PlaceInstead(doc, (FamilyInstance)e, (FamilySymbol)target!, result);
                    result.NewIds.Add($"{old} → {made.Id.Value}");
                    result.Changed.Add(old);
                    after.Add((old, made));
                    item.Id = made.Id.Value;
                    undo.Add(item);
                    continue;
                }
                if (type is not null && e.GetTypeId().Value != type.Value)
                {
                    if (!e.IsValidType(type)) { result.Failed.Add($"{old}: the new type is not valid for this element"); continue; }
                    e.ChangeTypeId(type);
                }
                if (r.ChangesSize)
                {
                    if (e is not MEPCurve piece) { result.Failed.Add($"{old}: only straight pieces change size"); continue; }
                    foreach ((BuiltInParameter bip, double mm) in SizeOf(piece, r))
                    {
                        Parameter? p = piece.get_Parameter(bip);
                        if (p is null || p.IsReadOnly) throw new InvalidOperationException("this size cannot be written on it");
                        p.Set(mm / FeetToMm);
                    }
                }
                result.Changed.Add(old);
                after.Add((old, e));
                undo.Add(item);
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
            {
                result.Failed.Add($"{old}: {ex.Message}");
            }
        }
        doc.Regenerate();
        foreach ((long old, Element e) in after)
        {
            (List<Kept> values, HashSet<long> joined) = before[old];
            foreach (Kept k in values)
            {
                Parameter? p = e.LookupParameter(k.Name);
                if (p is null) { result.Lost.Add($"{k.Name} → {e.Id.Value}"); continue; }
                if (k.SameAs(p)) continue;
                if (p.IsReadOnly || p.StorageType != k.Storage) { result.Lost.Add($"{k.Name} → {e.Id.Value}"); continue; }
                try { k.WriteTo(p); result.Restored.Add($"{k.Name} → {e.Id.Value}"); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { result.Lost.Add($"{k.Name} → {e.Id.Value}"); }
            }
            if (!newFamily && joined.Count > 0 && !joined.IsSubsetOf(JoinedOwners(e))) result.Disconnected.Add(e.Id.Value);
        }
        result.Undo = new UndoData { Kind = "replace", Replaced = undo };
    }

    /// <summary>
    /// Places an element of the new family where the old one is, with the same turn, joins it to what
    /// the old one was joined to where it has a connector at the same point, and deletes the old one.
    /// </summary>
    static Element PlaceInstead(Document doc, FamilyInstance old, FamilySymbol symbol, ReplaceResult result)
    {
        if (!symbol.IsActive) { symbol.Activate(); doc.Regenerate(); }
        var spot = (LocationPoint)old.Location;
        XYZ point = spot.Point;
        double rotation = spot.Rotation;
        Level? level = doc.GetElement(old.LevelId) as Level;

        var joints = new List<(Connector Mine, List<Connector> Others)>();
        if (ConnectorsOf(old) is ConnectorSet set)
            foreach (Connector c in set)
            {
                if (!c.IsConnected) continue;
                var others = new List<Connector>();
                foreach (Connector o in c.AllRefs)
                    if (o.Owner is Element owner && owner.Id.Value != old.Id.Value && o.ConnectorType == ConnectorType.End) others.Add(o);
                if (others.Count > 0) joints.Add((c, others));
            }

        FamilyInstance made = level is null
            ? doc.Create.NewFamilyInstance(point, symbol, Autodesk.Revit.DB.Structure.StructuralType.NonStructural)
            : doc.Create.NewFamilyInstance(point, symbol, level, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
        doc.Regenerate();
        if (made.Location is LocationPoint placed)
        {
            if (placed.Point.DistanceTo(point) > 1e-6) ElementTransformUtils.MoveElement(doc, made.Id, point.Subtract(placed.Point));
            double turn = rotation - placed.Rotation;
            if (Math.Abs(turn) > 1e-9) ElementTransformUtils.RotateElement(doc, made.Id, Line.CreateBound(point, point.Add(XYZ.BasisZ)), turn);
            doc.Regenerate();
        }

        foreach ((Connector mine, List<Connector> others) in joints)
        {
            Connector? fresh = null;
            if (ConnectorsOf(made) is ConnectorSet madeSet)
                foreach (Connector c in madeSet)
                    if (c.Origin.DistanceTo(mine.Origin) < 5 / FeetToMm) { fresh = c; break; }
            foreach (Connector o in others)
            {
                try
                {
                    if (fresh is null) throw new InvalidOperationException("no connector at that point");
                    mine.DisconnectFrom(o);
                    fresh.ConnectTo(o);
                }
                catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
                {
                    if (!result.Reconnect.Contains(o.Owner.Id.Value)) result.Reconnect.Add(o.Owner.Id.Value);
                }
            }
        }
        doc.Delete(old.Id);
        return made;
    }

    // ---- undoing a change of the history -------------------------------------

    static double[] Xyz(XYZ p) => new[] { p.X, p.Y, p.Z };
    static XYZ Point(double[]? a) => a is { Length: 3 } ? new XYZ(a[0], a[1], a[2]) : throw new InvalidOperationException("the history has no point for this change");

    internal static ParameterUndoItem ValueOf(long id, Parameter p) => p.StorageType switch
    {
        StorageType.String => new ParameterUndoItem { Id = id, Storage = "String", Text = p.AsString(), HadValue = p.HasValue },
        StorageType.Integer => new ParameterUndoItem { Id = id, Storage = "Integer", Number = p.AsInteger(), HadValue = p.HasValue },
        StorageType.Double => new ParameterUndoItem { Id = id, Storage = "Double", Number = p.AsDouble(), HadValue = p.HasValue },
        StorageType.ElementId => new ParameterUndoItem { Id = id, Storage = "ElementId", Number = p.AsElementId()?.Value ?? -1, HadValue = p.HasValue },
        _ => new ParameterUndoItem { Id = id, Storage = "None", HadValue = false },
    };

    /// <summary>What an undo needs and touches. Reads only.</summary>
    internal static UndoCheck CheckUndoIn(Document doc, UndoData u)
    {
        var check = new UndoCheck();
        foreach (long id in u.Needed().Distinct())
            if (doc.GetElement(new ElementId(id)) is null) check.Missing.Add(id);
            else check.Touched.Add(id);
        if (u.Kind == "bypass" && doc.GetElement(new ElementId(u.Tail)) is MEPCurve tail && u.End is not null)
            foreach (Connector c in JoinedAt(tail, Point(u.End)))
                if (!check.Touched.Contains(c.Owner.Id.Value)) check.Touched.Add(c.Owner.Id.Value);
        if (u.Kind == "replace")
            foreach (ReplaceUndoItem item in u.Replaced ?? new())
            {
                if (doc.GetElement(new ElementId(item.TypeId)) is null) check.Warnings.Add($"The old type {item.TypeId} of element {item.Id} is no longer in the model: that element stays as it is.");
                if (doc.GetElement(new ElementId(item.Id)) is Element e)
                    foreach (long id in JoinedOwners(e)) if (!check.Touched.Contains(id)) check.Touched.Add(id);
            }
        if (u.Kind == "parameter" && (u.Values ?? new()).Any(v => !v.HadValue && v.Storage != "String"))
            check.Warnings.Add("Some elements had no value before: a number cannot go back to empty, so on those the value stays.");
        if (u.Kind == "bypass")
            check.Warnings.Add("The jump becomes one straight piece again; if there were several pieces in line, they come back as one, with the parameters of the first.");
        check.Warnings.Add("If the elements were changed by hand after this change, check the result.");
        return check;
    }

    /// <summary>Puts the model back as before the change. Must run inside a transaction.</summary>
    internal static UndoResult UndoIn(Document doc, UndoData u)
    {
        var result = new UndoResult();
        switch (u.Kind)
        {
            case "move":
            {
                List<ElementId> ids = (u.Moved ?? new()).Select(id => new ElementId(id)).Where(id => doc.GetElement(id) is not null).ToList();
                if (ids.Count > 0) ElementTransformUtils.MoveElements(doc, ids, FeetVector(u.DxMm, u.DyMm, u.DzMm));
                result.Restored.AddRange(ids.Select(id => id.Value));
                break;
            }
            case "bypass":
            {
                var piece = doc.GetElement(new ElementId(u.Piece)) as MEPCurve ?? throw new InvalidOperationException($"the piece {u.Piece} is no longer in the model");
                var tail = doc.GetElement(new ElementId(u.Tail)) as MEPCurve ?? throw new InvalidOperationException($"the piece {u.Tail} is no longer in the model");
                XYZ stays = Point(u.Stays), end = Point(u.End);
                // What comes after the jump is joined to the last piece: it is let go and joined again to the first one.
                var beyond = new List<(long Owner, XYZ At)>();
                Connector tailEnd = EndAt(tail, end);
                foreach (Connector other in JoinedAt(tail, end))
                {
                    beyond.Add((other.Owner.Id.Value, other.Origin));
                    tailEnd.DisconnectFrom(other);
                }
                if (u.Aside is not null)
                    foreach (long id in u.Carried ?? new())
                        if (doc.GetElement(new ElementId(id)) is not null)
                        {
                            ElementTransformUtils.MoveElement(doc, new ElementId(id), Point(u.Aside).Negate());
                            result.Restored.Add(id);
                        }
                List<ElementId> remove = (u.Remove ?? new()).Where(id => id != u.Piece).Select(id => new ElementId(id)).Where(id => doc.GetElement(id) is not null).ToList();
                ICollection<ElementId> gone = doc.Delete(remove);
                result.Removed.AddRange(remove.Select(id => id.Value));
                foreach (long id in u.Carried ?? new())
                    if (gone.Any(g => g.Value == id)) { result.Failed.Add($"{id}: it was fixed on the raised part and went with it; place it again by hand"); result.Restored.Remove(id); }
                doc.Regenerate();
                CutBack(piece, stays, end);
                doc.Regenerate();
                Connector mine = EndAt(piece, end);
                foreach ((long owner, XYZ at) in beyond)
                {
                    Connector? free = doc.GetElement(new ElementId(owner)) is Element o && ConnectorsOf(o) is ConnectorSet set
                        ? set.Cast<Connector>().Where(c => !c.IsConnected).OrderBy(c => c.Origin.DistanceTo(at)).FirstOrDefault(c => c.Origin.DistanceTo(at) < 5 / FeetToMm)
                        : null;
                    try
                    {
                        if (free is null) throw new InvalidOperationException("no free end there");
                        mine.ConnectTo(free);
                    }
                    catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
                    {
                        result.Reconnect.Add(owner);
                    }
                }
                result.Restored.Insert(0, piece.Id.Value);
                break;
            }
            case "replace":
            {
                var items = (u.Replaced ?? new()).Where(i => doc.GetElement(new ElementId(i.Id)) is not null && doc.GetElement(new ElementId(i.TypeId)) is not null).ToList();
                foreach (var group in items.GroupBy(i => (i.TypeId, Category: doc.GetElement(new ElementId(i.Id))?.Category?.Id.Value)))
                {
                    List<Element> elements = group.Select(i => doc.GetElement(new ElementId(i.Id))).ToList();
                    var back = new ReplaceResult();
                    ChangeAll(doc, elements, new ReplaceRequest { Ids = group.Select(i => i.Id).ToList(), TypeId = group.Key.TypeId }, back);
                    result.Restored.AddRange(back.Changed);
                    result.NewIds.AddRange(back.NewIds);
                    result.Failed.AddRange(back.Failed);
                    result.Reconnect.AddRange(back.Reconnect.Where(id => !result.Reconnect.Contains(id)));
                }
                foreach (ReplaceUndoItem item in items.Where(i => i.Sizes.Count > 0))
                {
                    if (doc.GetElement(new ElementId(item.Id)) is not Element e) continue;
                    foreach (SizeValue s in item.Sizes)
                    {
                        Parameter? p = e.get_Parameter((BuiltInParameter)s.Parameter);
                        if (p is null || p.IsReadOnly) { result.Failed.Add($"{item.Id}: its old size cannot be written"); break; }
                        p.Set(s.Value);
                    }
                }
                break;
            }
            case "parameter":
            {
                foreach (ParameterUndoItem v in u.Values ?? new())
                {
                    if (doc.GetElement(new ElementId(v.Id)) is not Element e || e.LookupParameter(u.Parameter ?? "") is not Parameter p || p.IsReadOnly)
                    {
                        result.Failed.Add($"{v.Id}: the parameter is no longer there or cannot be written");
                        continue;
                    }
                    bool done = v.Storage switch
                    {
                        "String" => p.Set(v.Text ?? ""),
                        "Integer" when v.HadValue => p.Set((int)(v.Number ?? 0)),
                        "Double" when v.HadValue => p.Set(v.Number ?? 0),
                        "ElementId" when v.HadValue => p.Set(new ElementId((long)(v.Number ?? -1))),
                        _ => false,
                    };
                    if (done) result.Restored.Add(v.Id);
                    else result.Failed.Add($"{v.Id}: it had no value before");
                }
                break;
            }
            default:
                throw new InvalidOperationException($"a change of kind '{u.Kind}' cannot be undone");
        }
        return result;
    }

    public List<string> ListViews(string prefix) => _bridge.Run(app =>
        new FilteredElementCollector(ActiveDoc(app)).OfClass(typeof(View3D)).Cast<View3D>()
            .Where(v => !v.IsTemplate && v.Name.StartsWith(prefix, StringComparison.Ordinal)).Select(v => v.Name).ToList());

    public List<string> DeleteViews(IReadOnlyList<string> names) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        var wanted = new HashSet<string>(names, StringComparer.Ordinal);
        List<View3D> views = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
            .Where(v => !v.IsTemplate && wanted.Contains(v.Name) && v.Name != ViewName && v.Id.Value != doc.ActiveView?.Id.Value).ToList();
        if (views.Count == 0) return new List<string>();
        Borrow(doc, views.Select(v => v.Id).ToList(), "la cancellazione delle viste");
        var deleted = new List<string>();
        using var transaction = new Transaction(doc, "Clash-MCP: viste dei gruppi risolti");
        transaction.Start();
        foreach (View3D v in views)
        {
            string name = v.Name;
            try { doc.Delete(v.Id); deleted.Add(name); }
            catch (Autodesk.Revit.Exceptions.ApplicationException e) { Log.Error($"cancellazione della vista '{name}'", e); }
        }
        transaction.Commit();
        Log.Write($"viste dei gruppi risolti: {deleted.Count} cancellate");
        return deleted;
    });

    public UndoCheck CheckUndo(UndoData undo) => _bridge.Run(app => CheckUndoIn(ActiveDoc(app), undo));

    public UndoResult Undo(UndoData undo) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        UndoCheck check = CheckUndoIn(doc, undo);
        if (check.Missing.Count > 0) throw new InvalidOperationException($"Elements {string.Join(", ", check.Missing.Take(10))} are no longer in the model: nothing was changed.");
        Borrow(doc, check.Touched.Select(id => new ElementId(id)).ToList(), "un annullamento");
        UndoResult result;
        using var transaction = new Transaction(doc, "Clash-MCP: annullamento");
        transaction.Start();
        try
        {
            result = UndoIn(doc, undo);
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            transaction.RollBack();
            Log.Error("annullamento", e);
            throw new InvalidOperationException("Revit could not undo the change, and nothing was changed: " + e.Message);
        }
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit did not accept the undo, and nothing was changed.");
        Log.Write($"annullamento ({undo.Kind}): {result.Restored.Count} rimessi, {result.Removed.Count} tolti, {result.Failed.Count} no");
        return result;
    });

    // ---- writing a parameter on many elements ------------------------------

    static string? Shown(Parameter p) => p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();

    static bool? YesNo(string text) => text.Trim().ToLowerInvariant() switch
    {
        "sì" or "si" or "yes" or "vero" or "true" or "1" => true,
        "no" or "falso" or "false" or "0" => false,
        _ => null,
    };

    static bool Writable(Parameter p) => !p.IsReadOnly && p.StorageType is StorageType.String or StorageType.Integer or StorageType.Double;

    static bool Same(Parameter p, string text) => p.StorageType switch
    {
        StorageType.String => (p.AsString() ?? "") == text,
        StorageType.Integer when IsYesNo(p) => YesNo(text) is bool b && (p.AsInteger() != 0) == b,
        _ => string.Equals((Shown(p) ?? "").Trim(), text.Trim(), StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>Writes a value given as text, as the program shows it. False when the text does not fit the parameter.</summary>
    internal static bool WriteText(Parameter p, string text) => p.StorageType switch
    {
        StorageType.String => p.Set(text),
        StorageType.Integer when IsYesNo(p) => YesNo(text) is bool b && p.Set(b ? 1 : 0),
        StorageType.Integer => int.TryParse(text.Trim(), out int n) ? p.Set(n) : p.SetValueString(text),
        StorageType.Double => p.SetValueString(text),
        _ => false,
    };

    public ParameterPlan TrySetParameter(SetParameterRequest r, int limit) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        var plan = new ParameterPlan();
        foreach (Element e in Choose(doc, r.Ids, r.SameTypeAs, r.Level, limit))
        {
            Parameter? p = e.LookupParameter(r.Name);
            if (p is null)
            {
                if (doc.GetElement(e.GetTypeId())?.LookupParameter(r.Name) is not null) plan.OnType.Add(e.Id.Value);
                else plan.Missing.Add(e.Id.Value);
                continue;
            }
            if (!Writable(p)) { plan.ReadOnly.Add(e.Id.Value); continue; }
            plan.Kind = IsYesNo(p) ? "yes/no" : p.StorageType.ToString();
            if (IsYesNo(p) && YesNo(r.Value) is null) throw new ArgumentException($"'{r.Value}' is not a yes/no value: give sì or no.");
            if (Same(p, r.Value)) { plan.Already.Add(e.Id.Value); continue; }
            plan.ToChange.Add(e.Id.Value);
            if (plan.Before.Count < 8) plan.Before.Add($"{e.Id.Value}: {Shown(p) ?? "(vuoto)"}");
        }
        if (plan.Kind == "Double") plan.Warnings.Add("A number without its unit is read in the units of the project: write it, e.g. 300 mm.");
        if (plan.OnType.Count > 0) plan.Warnings.Add($"On {plan.OnType.Count} elements the parameter belongs to the type: it is not changed, since it would change every element of that type.");
        return plan;
    });

    public ParameterResult SetParameter(SetParameterRequest r, int limit) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        List<Element> targets = Choose(doc, r.Ids, r.SameTypeAs, r.Level, limit)
            .Where(e => e.LookupParameter(r.Name) is Parameter p && Writable(p) && !Same(p, r.Value)).ToList();
        if (targets.Count == 0) throw new InvalidOperationException("No element would change.");
        Borrow(doc, targets.Select(e => e.Id).ToList(), "un cambio di parametro");

        var result = new ParameterResult();
        var before = new List<ParameterUndoItem>();
        using var transaction = new Transaction(doc, "Clash-MCP: cambio di parametro");
        transaction.Start();
        foreach (Element e in targets)
        {
            try
            {
                Parameter p = e.LookupParameter(r.Name);
                ParameterUndoItem old = ValueOf(e.Id.Value, p);
                if (WriteText(p, r.Value)) { result.Changed.Add(e.Id.Value); before.Add(old); }
                else result.Failed.Add($"{e.Id.Value}: the value does not fit this parameter");
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex)
            {
                result.Failed.Add($"{e.Id.Value}: {ex.Message}");
            }
        }
        if (result.Changed.Count == 0)
        {
            transaction.RollBack();
            throw new InvalidOperationException("Nothing was written: " + string.Join("; ", result.Failed.Take(5)));
        }
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit did not accept the change, and nothing was written.");
        Log.Write($"cambio di parametro: {result.Changed.Count} elementi, {result.Failed.Count} no");
        result.Undo = new UndoData { Kind = "parameter", Parameter = r.Name, Values = before };
        return result;
    });

    public ReplacePlan TryReplace(ReplaceRequest request, TestDefinition? test, SearchOptions options, int limit) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        List<Element> elements = ToReplace(doc, request, limit);
        var plan = new ReplacePlan { Elements = elements.Select(e => e.Id.Value).ToList(), Category = elements[0].Category?.Name ?? "" };
        foreach (Element e in elements)
        {
            string name = doc.GetElement(e.GetTypeId()) is ElementType t ? $"{t.FamilyName} : {t.Name}" : e.Name;
            plan.FromTypes[name] = plan.FromTypes.GetValueOrDefault(name) + 1;
        }
        if (request.TypeId is long typeId)
        {
            if (doc.GetElement(new ElementId(typeId)) is not ElementType to) throw new KeyNotFoundException($"No type with id {typeId}: see list_types.");
            if (to.Category?.Id.Value != elements[0].Category?.Id.Value)
            {
                if (to is not FamilySymbol)
                    throw new ArgumentException($"The type {typeId} is of the category «{to.Category?.Name}», the elements of «{plan.Category}»: only a family type can take the place of elements of another category.");
                if (elements.Any(x => x is not FamilyInstance fi || (fi.Host is not null && fi.Host is not Level) || fi.Location is not LocationPoint))
                    throw new ArgumentException("Only family elements placed by a point and not hosted on a wall or a face can take a family of another category. For the others choose a type of the same category, or replace them by hand.");
                if (request.ChangesSize) throw new ArgumentException("A size cannot be changed together with a family of another category.");
                plan.NewFamily = true;
            }
            plan.ToType = new TypeInfo { Id = to.Id.Value, Category = to.Category?.Name ?? "", CategoryCode = CodeOf(to.Category) ?? "", Family = to.FamilyName ?? "", Name = to.Name };
        }
        if (request.ChangesSize)
        {
            if (elements.Any(e => e is not MEPCurve)) throw new ArgumentException("Only straight trays, conduits, pipes and ducts change size; for other elements choose another type.");
            foreach (MEPCurve piece in elements.Cast<MEPCurve>())
            {
                SizeOf(piece, request); // says now when a size does not fit the kind of piece
                foreach (long id in JoinedOwners(piece))
                    if (doc.GetElement(new ElementId(id)) is Element joined && IsRunPiece(joined) && !plan.Fittings.Contains(id)) plan.Fittings.Add(id);
            }
        }
        plan.Touched = plan.Elements.Concat(plan.Fittings).Distinct().ToList();
        if (plan.NewFamily)
            foreach (Element e in elements)
                foreach (long id in JoinedOwners(e))
                    if (!plan.Touched.Contains(id)) plan.Touched.Add(id);

        // In a workshared model even a change that is undone may leave the elements borrowed: there the
        // trial only reads, and says so.
        if (doc.IsWorkshared)
        {
            plan.Warnings.Add("The model is workshared: the change was not tried, so that nothing is borrowed. Clashes, lost parameters and broken joints are known only after it is made.");
            return plan;
        }

        Run? run = test is null ? null : new Run { Doc = doc, Parts = Parts(doc, test.IncludeLinks), Test = test, Options = options };
        if (run is not null) PrepareSwitches(run); // opens families: must come before any transaction
        var trial = new ReplaceResult();
        using var transaction = new Transaction(doc, "Clash-MCP: prova di sostituzione");
        try
        {
            transaction.Start();
            if (run is not null) SwitchOff(run, transaction);
            ChangeAll(doc, elements, request, trial);
            if (run is not null)
            {
                var ids = new HashSet<long>(plan.Touched);
                Pairs(run, Items(run, run.NamesA, run.IsClearance), Items(run, run.NamesB, false), item => item.Model.IsHost && ids.Contains(item.Id));
                plan.Clashes = run.Result.Clashes;
                plan.Warnings.AddRange(run.Result.Warnings);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException e)
        {
            Log.Error("prova di sostituzione", e);
            throw new InvalidOperationException("Revit could not try the change: " + e.Message);
        }
        finally
        {
            if (transaction.HasStarted()) transaction.RollBack();
        }
        plan.Tried = true;
        plan.Reconnect = trial.Reconnect;
        plan.Lost = trial.Lost;
        plan.Disconnected = trial.Disconnected;
        plan.Warnings.AddRange(trial.Failed.Select(f => "Would not change: " + f));
        if (request.TypeId is not null && elements.Any(e => e is FamilyInstance))
            plan.Warnings.Add("A family of another kind may have its insertion point elsewhere: check the position of the new elements.");
        if (plan.NewFamily)
            plan.Warnings.Add("Each element is deleted and a new one placed: the new ones get new ids, so their clashes show as resolved and new at the next run.");
        return plan;
    });

    public ReplaceResult Replace(ReplaceRequest request, int limit) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        List<Element> elements = ToReplace(doc, request, limit);
        var touched = elements.Select(e => e.Id).ToList();
        bool newFamily = request.TypeId is long target && doc.GetElement(new ElementId(target)) is FamilySymbol symbol && symbol.Category?.Id.Value != elements[0].Category?.Id.Value;
        if (newFamily)
            foreach (Element e in elements)
                foreach (long id in JoinedOwners(e)) touched.Add(new ElementId(id));
        if (request.ChangesSize)
            foreach (Element e in elements)
                foreach (long id in JoinedOwners(e))
                    if (doc.GetElement(new ElementId(id)) is Element joined && IsRunPiece(joined)) touched.Add(joined.Id);
        Borrow(doc, touched.GroupBy(id => id.Value).Select(g => g.First()).ToList(), "una sostituzione");

        var result = new ReplaceResult();
        using var transaction = new Transaction(doc, "Clash-MCP: sostituzione");
        transaction.Start();
        try
        {
            ChangeAll(doc, elements, request, result);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException e)
        {
            transaction.RollBack();
            Log.Error("sostituzione", e);
            throw new InvalidOperationException("Revit could not make the change, and nothing was changed: " + e.Message);
        }
        if (result.Changed.Count == 0)
        {
            transaction.RollBack();
            throw new InvalidOperationException("No element could be changed, and nothing was changed: " + string.Join("; ", result.Failed.Take(5)));
        }
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("Revit did not accept the change, and nothing was changed.");
        Log.Write($"sostituzione: {result.Changed.Count} elementi cambiati, {result.Failed.Count} no, {result.Restored.Count} valori riscritti, {result.Lost.Count} persi");
        return result;
    });

    // ---- phases -----------------------------------------------------------

    /// <summary>
    /// The phase and the phase filter the project works with: the pair most views use. Not those of
    /// the open view: a search must give the same answer whatever the person happens to be looking at.
    /// </summary>
    static (ElementId Phase, ElementId Filter)? PhaseInUse(Document doc)
    {
        return new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
            .Select(PhaseOf).Where(p => p is not null).Select(p => p!.Value)
            .GroupBy(p => (p.Phase.Value, p.Filter.Value))
            .OrderByDescending(g => g.Count())
            .Select(g => ((ElementId, ElementId)?)g.First()).FirstOrDefault();
    }

    /// <summary>
    /// What the views of the project show: the elements that exist in a phase, as a phase filter presents
    /// them. A search that looks at everything reports clashes with walls already demolished and with
    /// installations not built yet.
    /// </summary>
    sealed class PhaseView
    {
        readonly Document _host;
        readonly Phase _phase;
        readonly PhaseFilter? _filter;
        readonly Dictionary<string, ElementId?> _inLinks = new();
        readonly HashSet<(string, long)> _hidden = new();

        PhaseView(Document host, Phase phase, PhaseFilter? filter)
        {
            _host = host; _phase = phase; _filter = filter;
            Text = $"phase «{phase.Name}»" + (filter is null ? ", no phase filter" : $", phase filter «{filter.Name}»");
        }

        public string Text { get; }
        public int Hidden => _hidden.Count;

        /// <summary>Null when every element is to be checked, or when the project says nothing about phases.</summary>
        public static PhaseView? For(Document doc, string? phaseName, string? filterName, List<string> warnings)
        {
            if (phaseName == "*") return null;
            try
            {
                Phase? phase = null;
                PhaseFilter? filter = null;
                (ElementId Phase, ElementId Filter)? inUse = PhaseInUse(doc);
                if (phaseName is not null)
                {
                    foreach (Phase p in doc.Phases)
                        if (string.Equals(p.Name, phaseName, StringComparison.OrdinalIgnoreCase)) phase = p;
                    if (phase is null)
                    {
                        warnings.Add($"The model has no phase named «{phaseName}»: every element was checked, whatever its phase.");
                        return null;
                    }
                }
                else phase = inUse is null ? null : doc.GetElement(inUse.Value.Phase) as Phase;
                if (phase is null) return null;

                if (filterName is not null)
                {
                    filter = new FilteredElementCollector(doc).OfClass(typeof(PhaseFilter)).Cast<PhaseFilter>()
                        .FirstOrDefault(x => string.Equals(x.Name, filterName, StringComparison.OrdinalIgnoreCase));
                    if (filter is null) warnings.Add($"The model has no phase filter named «{filterName}»: only what was demolished earlier or belongs to a later phase was left out.");
                }
                else filter = inUse is null ? null : doc.GetElement(inUse.Value.Filter) as PhaseFilter;
                return new PhaseView(doc, phase, filter);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                Log.Error("lettura delle fasi", e);
                return null;
            }
        }

        /// <summary>The phase of a linked model with the same name as ours. Without one, that model is not filtered.</summary>
        ElementId? PhaseIn(Document doc)
        {
            if (ReferenceEquals(doc, _host) || doc.Equals(_host)) return _phase.Id;
            string key = doc.PathName + "|" + doc.Title;
            if (!_inLinks.TryGetValue(key, out ElementId? id))
            {
                id = null;
                foreach (Phase p in doc.Phases)
                    if (string.Equals(p.Name, _phase.Name, StringComparison.OrdinalIgnoreCase)) id = p.Id;
                _inLinks[key] = id;
            }
            return id;
        }

        public bool Shows(Document doc, Element e)
        {
            bool shown = true;
            try
            {
                if (PhaseIn(doc) is not ElementId phase) return true;
                ElementOnPhaseStatus status = e.GetPhaseStatus(phase);
                shown = status switch
                {
                    ElementOnPhaseStatus.None => true,                                   // an element that has no phases
                    ElementOnPhaseStatus.Past or ElementOnPhaseStatus.Future => false,   // gone before, or not there yet
                    _ => _filter is null || _filter.GetPhaseStatusPresentation(status) != PhaseStatusPresentation.DontShow,
                };
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // An element that cannot say its phase is checked like any other.
            }
            if (!shown) _hidden.Add((doc.Title, e.Id.Value));
            return shown;
        }
    }

    // ---- buried networks -------------------------------------------------

    /// <summary>The text of a parameter of the element or of its type, by name.</summary>
    static string? ParamText(Document doc, Element e, string name)
    {
        foreach (Element? holder in new[] { e, doc.GetElement(e.GetTypeId()) })
        {
            Parameter? p = holder?.LookupParameter(name);
            if (p is null || !p.HasValue) continue;
            string? text = p.StorageType == StorageType.String ? p.AsString() : p.AsValueString();
            if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
        }
        return null;
    }

    static bool JoinedTo(Connector connector, Element element)
    {
        foreach (Connector other in connector.AllRefs)
            if (other.Owner is Element owner && owner.Id.Value == element.Id.Value) return true;
        return false;
    }

    /// <summary>
    /// The straight piece joined to this end, going through fittings that only bend or couple.
    /// Null at a junction, a device or a free end.
    /// </summary>
    static Element? NextRun(Element run, XYZ end)
    {
        try
        {
            Connector? leaving = EndConnectors(run).FirstOrDefault(c => c.Origin.DistanceTo(end) < JoinedWithin);
            Element from = run;
            for (int step = 0; step < 6 && leaving is not null; step++)
            {
                Element? other = null;
                foreach (Connector c in leaving.AllRefs)
                    if (c.ConnectorType == ConnectorType.End && c.Owner is Element owner && owner.Id.Value != from.Id.Value && owner is MEPCurve or FamilyInstance)
                    {
                        other = c.Owner;
                        break;
                    }
                if (other is null) return null;
                if (other is MEPCurve) return other;
                if (!IsRunPiece(other)) return null;
                List<Connector> ends = EndConnectors(other).ToList();
                if (ends.Count != 2) return null;
                Element cameFrom = from;
                leaving = ends.FirstOrDefault(c => !JoinedTo(c, cameFrom));
                from = other;
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // An element that cannot say what it is joined to ends the line there.
        }
        return null;
    }

    static readonly string[] GroundCodes = { "OST_Toposolid", "OST_Topography", "OST_Floors" };

    /// <summary>Looks straight up from a point for the ground, and says how far it is, in feet.</summary>
    sealed class GroundFinder
    {
        readonly Document _doc;
        readonly ReferenceIntersector _rays;
        readonly HashSet<string> _names;

        GroundFinder(Document doc, ReferenceIntersector rays, HashSet<string> names) { _doc = doc; _rays = rays; _names = names; }

        public static GroundFinder? For(Document doc, BuriedSettings settings, List<string> warnings)
        {
            HashSet<string> names = NameSet(settings.GroundCategories.Count > 0 ? settings.GroundCategories : GroundCodes);
            // Rays see what a 3D view shows: one without a cut, and not the view of the register, which is cut.
            View3D? view = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                .Where(v => !v.IsTemplate).OrderBy(v => v.IsSectionBoxActive ? 1 : 0).ThenBy(v => v.Name == ViewName ? 1 : 0).FirstOrDefault();
            if (view is null)
            {
                warnings.Add("The depth below the ground could not be measured: the model has no 3D view to look for the ground in.");
                return null;
            }
            var filters = new List<ElementFilter> { new ElementClassFilter(typeof(RevitLinkInstance)) };
            foreach (Category category in doc.Settings.Categories)
                if (InNames(category, names)) filters.Add(new ElementCategoryFilter(category.Id));
            var rays = new ReferenceIntersector(new LogicalOrFilter(filters), FindReferenceTarget.Face, view) { FindReferencesInRevitLinks = true };
            warnings.Add($"The ground was looked for in the 3D view «{view.Name}»: terrain and floors hidden in that view, or of another phase, are not seen.");
            return new GroundFinder(doc, rays, names);
        }

        public double? Above(XYZ point)
        {
            try
            {
                foreach (ReferenceWithContext hit in _rays.Find(point, XYZ.BasisZ).OrderBy(h => h.Proximity))
                {
                    Reference reference = hit.GetReference();
                    Element? found = _doc.GetElement(reference.ElementId);
                    if (found is RevitLinkInstance link) found = link.GetLinkDocument()?.GetElement(reference.LinkedElementId);
                    if (found is not null && InNames(found.Category, _names)) return hit.Proximity;
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // No answer for this point: the others may still give one.
            }
            return null;
        }
    }

    public BuriedModel ReadBuried(BuriedSettings settings) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        var model = new BuriedModel();
        HashSet<string> names = NameSet(settings.Categories);
        (double Low, double High)? band = settings.Level is null ? null : LevelBand(doc, settings.Level);
        bool wantsCover = settings.MinCoverMm.Count > 0;
        GroundFinder? ground = wantsCover && settings.Ground == "surface" ? GroundFinder.For(doc, settings, model.Warnings) : null;
        double? fixedGround = settings.Ground == "elevation" ? settings.GroundElevationMm / FeetToMm : null;
        int withoutNetwork = 0;
        PhaseView? phases = PhaseView.For(doc, null, null, model.Warnings);

        foreach (ModelPart part in Parts(doc, settings.IncludeLinks))
        {
            foreach (Element e in ElementsOf(part.Doc, names))
            {
                if (e is not MEPCurve || Ends(e) is not (XYZ from, XYZ to)) continue;
                if (phases is not null && !phases.Shows(part.Doc, e)) continue;
                if (!string.IsNullOrWhiteSpace(settings.FilterParameter) &&
                    ParamText(part.Doc, e, settings.FilterParameter!)?.Contains(settings.FilterContains ?? "", StringComparison.OrdinalIgnoreCase) != true) continue;
                XYZ p0 = part.IsHost ? from : part.ToHost.OfPoint(from), p1 = part.IsHost ? to : part.ToHost.OfPoint(to);
                const double eps = 1e-6;
                if (band is not null && !(Math.Max(p0.Z, p1.Z) > band.Value.Low + eps && Math.Min(p0.Z, p1.Z) < band.Value.High - eps)) continue;

                double? round = Length(e, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER) ?? Length(e, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM)
                             ?? Length(e, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM) ?? Length(e, BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)
                             ?? Length(e, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                double width = round ?? Length(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM) ?? Length(e, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM) ?? 0;
                double height = round ?? Length(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) ?? Length(e, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) ?? 0;

                ElementInfo info = Info(part, e, false);
                string? network = ParamText(part.Doc, e, settings.NetworkParameter);
                if (network is null) withoutNetwork++;
                var run = new BuriedRun
                {
                    Element = info,
                    Network = network ?? info.System ?? info.Category,
                    X0 = p0.X * FeetToMm, Y0 = p0.Y * FeetToMm, Z0 = p0.Z * FeetToMm,
                    X1 = p1.X * FeetToMm, Y1 = p1.Y * FeetToMm, Z1 = p1.Z * FeetToMm,
                    Round = round is not null, HalfWidthMm = width * FeetToMm / 2, HalfHeightMm = height * FeetToMm / 2,
                };
                if (NextRun(e, from) is Element before) run.NextAtStart = BuriedEngine.RefOf(Info(part, before, false));
                if (NextRun(e, to) is Element then) run.NextAtEnd = BuriedEngine.RefOf(Info(part, then, false));

                if (wantsCover)
                {
                    double top = height / 2;
                    if (fixedGround is double level) run.CoverMm = Math.Round((level - Math.Max(p0.Z, p1.Z) - top) * FeetToMm);
                    else if (ground is not null)
                    {
                        // Every two metres or so, and at both ends: the shallowest point is what counts.
                        int steps = Math.Clamp((int)Math.Ceiling(p0.DistanceTo(p1) * FeetToMm / 2000), 1, 10);
                        double? least = null;
                        for (int i = 0; i <= steps; i++)
                        {
                            XYZ at = p0.Add(p1.Subtract(p0).Multiply((double)i / steps));
                            if (ground.Above(new XYZ(at.X, at.Y, at.Z + top)) is double up && (least is null || up < least)) least = up;
                        }
                        if (least is not null) run.CoverMm = Math.Round(least.Value * FeetToMm);
                    }
                }
                model.Runs.Add(run);
            }

            if (!string.IsNullOrWhiteSpace(settings.ChamberNameContains) && (settings.MaxPullLengthM is not null || settings.MaxBends is not null))
                foreach (FamilyInstance instance in new FilteredElementCollector(part.Doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                {
                    string name = (instance.Symbol?.FamilyName ?? "") + " " + instance.Name;
                    if (!name.Contains(settings.ChamberNameContains!, StringComparison.OrdinalIgnoreCase)) continue;
                    Box box = Box.Of(instance.get_BoundingBox(null), part.IsHost ? null : part.ToHost);
                    if (box.IsEmpty) continue;
                    model.Chambers.Add(new BuriedChamber
                    {
                        Element = Info(part, instance, false),
                        MinX = box.MinX * FeetToMm, MinY = box.MinY * FeetToMm, MinZ = box.MinZ * FeetToMm,
                        MaxX = box.MaxX * FeetToMm, MaxY = box.MaxY * FeetToMm, MaxZ = box.MaxZ * FeetToMm,
                    });
                }
        }
        if (withoutNetwork > 0)
            model.Warnings.Add($"{withoutNetwork} pieces have no value in the parameter «{settings.NetworkParameter}»: their network was taken from the system name or from the category.");
        if (phases is not null)
            model.Warnings.Add($"The model was read as the views show it: {phases.Text}. {phases.Hidden} pieces demolished earlier, of a later phase or hidden by the phase filter were left out.");
        Log.Write($"interrati: {model.Runs.Count} tratti, {model.Chambers.Count} pozzetti");
        return model;
    });

    // ---- geometry parts --------------------------------------------------

    public IReadOnlyList<GeometryPart> DescribeGeometry(IReadOnlyList<string> categories) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        List<ModelPart> parts = Parts(doc, true);
        var result = new List<GeometryPart>();
        foreach (string category in categories)
        {
            HashSet<string> one = NameSet(new[] { category });
            var stats = new Dictionary<string, (int Elements, int Solids, double Volume)>(StringComparer.OrdinalIgnoreCase);
            int sampled = 0;
            foreach (ModelPart part in parts)
            {
                foreach (Element e in ElementsOf(part.Doc, one))
                {
                    if (sampled++ >= SampleSize) break;
                    foreach (IGrouping<string, PartSolid> g in Solids.Of(part, e).GroupBy(s => s.Part ?? "", StringComparer.OrdinalIgnoreCase))
                    {
                        (int elements, int solids, double volume) = stats.GetValueOrDefault(g.Key);
                        stats[g.Key] = (elements + 1, solids + g.Count(), volume + g.Sum(s => s.Volume));
                    }
                }
            }
            foreach ((string name, (int elements, int solids, double volume)) in stats)
                result.Add(new GeometryPart
                {
                    Category = category, Subcategory = name, Elements = elements, Solids = solids,
                    AverageVolumeCm3 = Math.Round(volume / elements * CubicFeetToCm3, 1),
                });
            result.AddRange(CanSwitch(doc) ? SwitchedByTrying(doc, parts[0], category) : SwitchedByReading(doc, category));
        }
        return result;
    });

    /// <summary>
    /// The yes/no parameters of a category that add or remove solids. Found by trying: each parameter
    /// is flipped on one element inside a transaction that is rolled back, and the volume is compared.
    /// </summary>
    static List<GeometryPart> SwitchedByTrying(Document doc, ModelPart host, string category)
    {
        var found = new List<GeometryPart>();
        // name -> (elements that have it, elements with it on, element to measure, element or type that holds it)
        var seen = new Dictionary<string, (int Have, int On, ElementId Sample, ElementId Holder)>(StringComparer.OrdinalIgnoreCase);
        int sampled = 0;
        foreach (Element e in ElementsOf(doc, NameSet(new[] { category })))
        {
            if (sampled++ >= SampleSize) break;
            var holders = new List<Element> { e };
            if (doc.GetElement(e.GetTypeId()) is Element type) holders.Add(type);
            foreach (Element holder in holders)
            {
                foreach (Parameter p in holder.Parameters)
                {
                    string? name = p.Definition?.Name;
                    if (string.IsNullOrEmpty(name) || p.IsReadOnly || !IsYesNo(p)) continue;
                    bool on = p.AsInteger() == 1;
                    seen.TryGetValue(name, out var s);
                    bool takeSample = s.Have == 0 || (on && s.On == 0);
                    seen[name] = (s.Have + 1, s.On + (on ? 1 : 0), takeSample ? e.Id : s.Sample, takeSample ? holder.Id : s.Holder);
                }
            }
        }

        foreach ((string name, (int have, int on, ElementId sampleId, ElementId holderId)) in seen.Take(MaxSwitchParameters))
        {
            double change = 0;
            using var transaction = new Transaction(doc, "Clash-MCP: analisi");
            transaction.Start();
            try
            {
                double before = Volume(host, doc.GetElement(sampleId));
                Parameter? p = doc.GetElement(holderId)?.LookupParameter(name);
                if (p is not null && p.Set(p.AsInteger() == 1 ? 0 : 1))
                {
                    doc.Regenerate();
                    change = Math.Abs(Volume(host, doc.GetElement(sampleId)) - before);
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // A parameter Revit refuses to change is not one that switches geometry freely.
            }
            finally
            {
                transaction.RollBack();
            }
            if (change * CubicFeetToCm3 < 0.01) continue;
            found.Add(new GeometryPart
            {
                Category = category, Parameter = name, Elements = have, SwitchedOn = on,
                AverageVolumeCm3 = Math.Round(change * CubicFeetToCm3, 1),
            });
        }
        return found;
    }

    /// <summary>The same, for a model where nothing may be changed: read from the families of a sample of elements.</summary>
    static List<GeometryPart> SwitchedByReading(Document doc, string category)
    {
        var switches = new FamilySwitches();
        var families = new HashSet<long>();
        var stats = new Dictionary<string, (int Have, int On, double Volume)>(StringComparer.OrdinalIgnoreCase);
        int sampled = 0;
        foreach (Element e in ElementsOf(doc, NameSet(new[] { category })))
        {
            if (sampled++ >= SampleSize) break;
            if (e is not FamilyInstance instance || instance.Symbol?.Family is not Family family) continue;
            if (!families.Contains(family.Id.Value))
            {
                if (families.Count >= MaxFamiliesToOpen) continue;
                families.Add(family.Id.Value);
                switches.Inspect(doc, e);
            }
            foreach ((string parameter, double volume) in switches.Found(doc, instance))
            {
                Parameter? p = e.LookupParameter(parameter) ?? instance.Symbol.LookupParameter(parameter);
                bool on = p is not null && IsYesNo(p) && p.AsInteger() == 1;
                (int have, int onCount, double total) = stats.GetValueOrDefault(parameter);
                stats[parameter] = (have + 1, onCount + (on ? 1 : 0), total + volume);
            }
        }
        return stats.Select(s => new GeometryPart
        {
            Category = category, Parameter = s.Key, Elements = s.Value.Have, SwitchedOn = s.Value.On,
            AverageVolumeCm3 = Math.Round(s.Value.Volume / s.Value.Have * CubicFeetToCm3, 1),
        }).ToList();
    }

    static double Volume(ModelPart host, Element? e) => e is null ? 0 : Solids.Of(host, e).Sum(s => s.Volume);

    // ---- view ------------------------------------------------------------

    public ViewImage? Show(IReadOnlyList<ElementRef> elements, bool sectionBox, ImageKind image = ImageKind.None) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        UIDocument ui = app.ActiveUIDocument;
        (Box box, List<ElementId> hostIds) = Frame(Parts(doc, true), elements);
        if (box.IsEmpty) throw new InvalidOperationException("None of these elements is in the model any more. Run the test again.");

        View3D view;
        using (var transaction = new Transaction(doc, "Clash-MCP: vista"))
        {
            transaction.Start();
            View3D? existing = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                       .FirstOrDefault(v => !v.IsTemplate && v.Name == ViewName);
            view = existing ?? CreateView(doc);
            MatchPhase(doc, view, existing is null);
            if (sectionBox) Cut(view, box);
            else view.IsSectionBoxActive = false;
            Outline(doc, view, hostIds);
            transaction.Commit();
        }

        ui.ActiveView = view;
        ui.Selection.SetElementIds(hostIds);
        if (hostIds.Count > 0) ui.ShowElements(hostIds);
        else ui.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id)?.ZoomToFit();

        // Only a cut view is worth a picture: without the cut it would show the whole building.
        return image != ImageKind.None && sectionBox ? Picture(doc, view, image) : null;
    });

    /// <summary>The box of the elements in host coordinates, and those of them that are in the host model.</summary>
    internal static (Box Box, List<ElementId> HostIds) Frame(List<ModelPart> parts, IReadOnlyList<ElementRef> elements)
    {
        Box box = Box.Empty;
        var hostIds = new List<ElementId>();
        foreach (ElementRef r in elements)
        {
            ModelPart? part = parts.FirstOrDefault(p => string.Equals(p.Name, r.Document, StringComparison.OrdinalIgnoreCase));
            Element? e = part?.Doc.GetElement(new ElementId(r.Id));
            if (part is null || e is null) continue;
            box = box.Union(Box.Of(e.get_BoundingBox(null), part.IsHost ? null : part.ToHost));
            if (part.IsHost) hostIds.Add(e.Id);
        }
        return (box, hostIds);
    }

    /// <summary>Cuts the view around the box, with about half a metre all around.</summary>
    internal static void Cut(View3D view, Box box)
    {
        box = box.Grow(1.5); // feet
        view.IsSectionBoxActive = true;
        view.SetSectionBox(new BoundingBoxXYZ
        {
            Min = new XYZ(box.MinX, box.MinY, box.MinZ),
            Max = new XYZ(box.MaxX, box.MaxY, box.MaxZ),
        });
    }

    string _outlinedIn = "";
    List<ElementId> _outlined = new();
    /// <summary>The colours put in the view of the register, by element, so that an outline taken away gives them back.</summary>
    string _coloredIn = "";
    Dictionary<long, Color> _colors = new();
    ElementId? _solid;

    Color? ColorOf(Document doc, ElementId id) => _coloredIn == doc.Title && _colors.TryGetValue(id.Value, out Color? c) ? c : null;

    /// <summary>The look of a coloured element: lines and faces of the colour, faces filled solid.</summary>
    internal static OverrideGraphicSettings Colored(Color c, ElementId? solid)
    {
        var o = new OverrideGraphicSettings();
        o.SetProjectionLineColor(c);
        if (solid is not null)
        {
            o.SetSurfaceForegroundPatternId(solid);
            o.SetSurfaceForegroundPatternColor(c);
            o.SetCutForegroundPatternId(solid);
            o.SetCutForegroundPatternColor(c);
        }
        return o;
    }

    internal static ElementId? SolidFill(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
            .FirstOrDefault(f => f.GetFillPattern().IsSolidFill)?.Id;

    public ColorResult ColorView(IReadOnlyList<ElementColor> colors, IReadOnlyList<ElementRef> previous) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        var result = new ColorResult { View = ViewName };
        var now = new Dictionary<long, Color>();
        foreach (ElementColor c in colors)
        {
            if (c.Element.Document.Length > 0) { result.Linked++; continue; }
            if (doc.GetElement(new ElementId(c.Element.Id)) is null) { result.Missing++; continue; }
            now[c.Element.Id] = new Color(c.R, c.G, c.B);
        }
        using (var transaction = new Transaction(doc, "Clash-MCP: colori della vista"))
        {
            transaction.Start();
            View3D? existing = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                       .FirstOrDefault(v => !v.IsTemplate && v.Name == ViewName);
            View3D view = existing ?? CreateView(doc);
            if (existing is null) MatchPhase(doc, view, true);
            ElementId? solid = SolidFill(doc);
            foreach (ElementRef r in previous)
            {
                if (r.Document.Length > 0 || now.ContainsKey(r.Id) || doc.GetElement(new ElementId(r.Id)) is null) continue;
                try { view.SetElementOverrides(new ElementId(r.Id), new OverrideGraphicSettings()); result.Cleared++; }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            }
            foreach ((long id, Color color) in now)
            {
                try { view.SetElementOverrides(new ElementId(id), Colored(color, solid)); result.Colored++; }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { result.Missing++; } // an element the view cannot draw
            }
            transaction.Commit();
            _solid = solid;
        }
        _colors = now;
        _coloredIn = doc.Title;
        return result;
    });

    public List<GroupViewResult> SaveViews(IReadOnlyList<GroupView> views) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        using var transaction = new Transaction(doc, "Clash-MCP: viste dei gruppi");
        transaction.Start();
        List<GroupViewResult> results = SaveViewsIn(doc, views);
        transaction.Commit();
        return results;
    });

    /// <summary>Creates or updates the views of the groups. Must run inside a transaction.</summary>
    internal static List<GroupViewResult> SaveViewsIn(Document doc, IReadOnlyList<GroupView> views)
    {
        List<ModelPart> parts = Parts(doc, true);
        var results = new List<GroupViewResult>();
        List<View3D> all = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().Where(v => !v.IsTemplate).ToList();
        foreach (GroupView g in views)
        {
            (Box box, _) = Frame(parts, g.Elements);
            if (box.IsEmpty) { results.Add(new GroupViewResult { Name = g.Name, Outcome = "missing" }); continue; }
            View3D? existing = all.FirstOrDefault(v => v.Name == g.Name);
            View3D? view = existing;
            try
            {
                view ??= CreateView(doc, g.Name);
                MatchPhase(doc, view, existing is null);
                Cut(view, box);
                results.Add(new GroupViewResult { Name = g.Name, Outcome = existing is null ? "created" : "updated" });
                if (existing is null) all.Add(view);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                // Most often the name is taken by a view of another kind: the new view is taken away again.
                if (existing is null && view is not null) doc.Delete(view.Id);
                Log.Write($"vista del gruppo '{g.Name}' non salvata: {e.Message}");
                results.Add(new GroupViewResult { Name = g.Name, Outcome = "refused" });
            }
        }
        return results;
    }

    /// <summary>
    /// Draws the shown elements with thick red edges in the view of the register, so that they stand out
    /// in a picture, and puts back the ones shown before. Elements of linked models cannot be marked.
    /// </summary>
    void Outline(Document doc, View3D view, List<ElementId> ids)
    {
        // An element coloured by the register keeps its colour under the outline and gets it back after.
        if (_outlinedIn == doc.Title)
            foreach (ElementId old in _outlined)
                if (doc.GetElement(old) is not null)
                    view.SetElementOverrides(old, ColorOf(doc, old) is Color kept ? Colored(kept, _solid) : new OverrideGraphicSettings());
        foreach (ElementId id in ids)
        {
            OverrideGraphicSettings red = ColorOf(doc, id) is Color c ? Colored(c, _solid) : new OverrideGraphicSettings();
            red.SetProjectionLineColor(new Color(220, 0, 0));
            red.SetProjectionLineWeight(6);
            view.SetElementOverrides(id, red);
        }
        _outlined = ids.ToList();
        _outlinedIn = doc.Title;
    }

    /// <summary>A picture of the view as a file image, or null when the program could not make it.</summary>
    internal static ViewImage? Picture(Document doc, View3D view, ImageKind kind)
    {
        string dir = Path.Combine(Path.GetTempPath(), "clash-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            ImageFileType type = kind == ImageKind.Png ? ImageFileType.PNG : ImageFileType.JPEGMedium;
            var options = new ImageExportOptions
            {
                // The program adds the name of the view and the extension: the file is found by looking in the folder.
                FilePath = Path.Combine(dir, "view"),
                ExportRange = ExportRange.SetOfViews,
                HLRandWFViewsFileType = type,
                ShadowViewsFileType = type,
                ZoomType = ZoomFitType.FitToPage,
                FitDirection = FitDirectionType.Horizontal,
                PixelSize = 1200,
                ImageResolution = ImageResolution.DPI_150,
            };
            options.SetViewsAndSheets(new List<ElementId> { view.Id });
            doc.ExportImage(options);
            string? file = Directory.GetFiles(dir).FirstOrDefault();
            return file is null ? null : new ViewImage(kind == ImageKind.Png ? "image/png" : "image/jpeg", File.ReadAllBytes(file));
        }
        catch (Exception e) when (e is Autodesk.Revit.Exceptions.ApplicationException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try { Directory.Delete(dir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    static readonly HashSet<ViewType> ModelViews = new()
    {
        ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.EngineeringPlan, ViewType.AreaPlan,
        ViewType.Section, ViewType.Elevation, ViewType.Detail, ViewType.ThreeD,
    };

    /// <summary>The phase and the phase filter of a view of the model, or null when it has none.</summary>
    internal static (ElementId Phase, ElementId Filter)? PhaseOf(View v)
    {
        if (v.IsTemplate || !ModelViews.Contains(v.ViewType)) return null;
        ElementId? phase = v.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId();
        ElementId? filter = v.get_Parameter(BuiltInParameter.VIEW_PHASE_FILTER)?.AsElementId();
        if (phase is null || phase.Value <= 0 || filter is null) return null;
        return (phase, filter);
    }

    /// <summary>
    /// Gives the view of the register the phase and the phase filter the project works with, so that it
    /// shows what the other views show and not, for instance, what has been demolished. They are taken
    /// from the view the person is looking at; when that is the view of the register itself, a new view
    /// takes the pair most used among the other views and an existing one keeps what it has.
    /// </summary>
    internal static void MatchPhase(Document doc, View3D view, bool isNew)
    {
        try
        {
            (ElementId Phase, ElementId Filter)? pair = null;
            if (doc.ActiveView is View active && active.Id.Value != view.Id.Value) pair = PhaseOf(active);
            if (pair is null && isNew)
                pair = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                    .Where(v => v.Id.Value != view.Id.Value)
                    .Select(PhaseOf).Where(p => p is not null).Select(p => p!.Value)
                    .GroupBy(p => (p.Phase.Value, p.Filter.Value))
                    .OrderByDescending(g => g.Count())
                    .Select(g => ((ElementId, ElementId)?)g.First()).FirstOrDefault();
            if (pair is not (ElementId phase, ElementId filter)) return;
            Parameter? p1 = view.get_Parameter(BuiltInParameter.VIEW_PHASE), p2 = view.get_Parameter(BuiltInParameter.VIEW_PHASE_FILTER);
            if (p1 is { IsReadOnly: false } && p1.AsElementId()?.Value != phase.Value) p1.Set(phase);
            if (p2 is { IsReadOnly: false } && p2.AsElementId()?.Value != filter.Value) p2.Set(filter);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            // A view that cannot take the phase is still better than no view.
        }
    }

    internal static View3D CreateView(Document doc, string name = ViewName)
    {
        ViewFamilyType type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
            .First(t => t.ViewFamily == ViewFamily.ThreeDimensional);
        View3D view = View3D.CreateIsometric(doc, type.Id);
        try { view.Name = name; }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            doc.Delete(view.Id); // a view without its name would only be in the way
            throw;
        }
        return view;
    }
}
