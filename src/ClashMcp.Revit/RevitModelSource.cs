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

    readonly RevitBridge _bridge;

    public RevitModelSource(RevitBridge bridge) => _bridge = bridge;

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
        string path = doc.PathName;
        bool besideModel = !string.IsNullOrEmpty(path) && !doc.IsModelInCloud && Path.IsPathRooted(path);
        string store = besideModel
            ? Path.ChangeExtension(path, ".clash.json")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clash-MCP", SafeName(doc.Title) + ".clash.json");
        return new ModelInfo { Title = doc.Title, StorePath = store };
    });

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
            }
        }
        foreach ((string name, int count) in counts) summary.Categories[name] = count;
        return summary;
    });

    /// <summary>The elements of a model whose category has one of the given names.</summary>
    static IEnumerable<Element> ElementsOf(Document doc, ICollection<string> categoryNames)
    {
        var filters = new List<ElementFilter>();
        foreach (Category category in doc.Settings.Categories)
            if (categoryNames.Contains(category.Name))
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
            Name = type is ElementType t ? $"{t.FamilyName} : {t.Name}" : e.Name,
            Level = LevelName(doc, e),
            System = Text(e, BuiltInParameter.RBS_SYSTEM_NAME_PARAM)
                     ?? e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)?.AsValueString()
                     ?? e.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM)?.AsValueString(),
            SizeMm = SizeMm(e),
            IfcGuid = Text(e, BuiltInParameter.IFC_GUID),
        };
        AddParameters(info.Params, e, allParameters);
        if (type is not null) AddParameters(info.Params, type, allParameters);
        return info;
    }

    static ElementInfo WithPart(ElementInfo info, string? part) => new()
    {
        Id = info.Id, UniqueId = info.UniqueId, IfcGuid = info.IfcGuid, Document = info.Document, Category = info.Category,
        Name = info.Name, Level = info.Level, System = info.System, SizeMm = info.SizeMm, Part = part, Params = info.Params,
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

    sealed class Item
    {
        public required (int Part, long Id) Key;
        public required List<PartSolid> Solids;
        public required Box Box;
        public required ElementInfo Info;
    }

    public SearchResult FindClashes(TestDefinition test, IReadOnlyList<GeometryExclusion> exclusions, Action<int, int> progress) =>
        _bridge.Run(app => Search(ActiveDoc(app), test, exclusions, progress));

    static SearchResult Search(Document doc, TestDefinition test, IReadOnlyList<GeometryExclusion> exclusions, Action<int, int> progress)
    {
        var result = new SearchResult();
        List<ModelPart> parts = Parts(doc, test.IncludeLinks);
        HashSet<string> namesA = NameSet(test.CategoriesA), namesB = NameSet(test.CategoriesB);
        (double Low, double High)? band = test.Level is null ? null : LevelBand(doc, test.Level);

        // Solids switched by an excluded yes/no parameter are removed by switching the parameter off
        // for the time of the search, inside a transaction that is always rolled back.
        using var transaction = new Transaction(doc, "Clash-MCP: ricerca");
        try
        {
            SwitchOff(doc, transaction, exclusions, NameSet(namesA.Concat(namesB)), parts.Count > 1, result.Warnings);

            var cache = new Dictionary<(int, long), Item?>();
            List<Item> a = Items(parts, namesA, exclusions, band, cache);
            List<Item> b = Items(parts, namesB, exclusions, band, cache);
            var seen = new HashSet<((int, long), (int, long))>();

            for (int i = 0; i < a.Count; i++)
            {
                progress(i, a.Count);
                Item x = a[i];
                foreach (Item y in b)
                {
                    if (x.Key == y.Key || !x.Box.Overlaps(y.Box)) continue;
                    var pair = x.Key.CompareTo(y.Key) <= 0 ? (x.Key, y.Key) : (y.Key, x.Key);
                    if (!seen.Add(pair)) continue;
                    Solids.Hit? hit = Solids.Intersect(x.Solids, y.Solids);
                    if (hit is null) continue;
                    result.Clashes.Add(new RawClash
                    {
                        A = WithPart(x.Info, hit.PartA),
                        B = WithPart(y.Info, hit.PartB),
                        VolumeCm3 = hit.Volume * CubicFeetToCm3,
                        X = hit.Point.X * FeetToM,
                        Y = hit.Point.Y * FeetToM,
                        Z = hit.Point.Z * FeetToM,
                        Verified = hit.Verified,
                    });
                }
            }
            progress(a.Count, a.Count);
        }
        finally
        {
            if (transaction.HasStarted()) transaction.RollBack();
        }
        return result;
    }

    /// <summary>The elements of the given categories with their checked solids, in every model, inside the level band.</summary>
    static List<Item> Items(List<ModelPart> parts, HashSet<string> names, IReadOnlyList<GeometryExclusion> exclusions,
        (double Low, double High)? band, Dictionary<(int, long), Item?> cache)
    {
        var items = new List<Item>();
        for (int p = 0; p < parts.Count; p++)
        {
            ModelPart part = parts[p];
            foreach (Element e in ElementsOf(part.Doc, names))
            {
                (int, long) key = (p, e.Id.Value);
                if (!cache.TryGetValue(key, out Item? item))
                {
                    string category = e.Category?.Name ?? "";
                    List<PartSolid> solids = Solids.Of(part, e)
                        .Where(s => !exclusions.Any(x => x.Parameter is null && x.Covers(category, s.Part))).ToList();
                    Box box = solids.Aggregate(Box.Empty, (acc, s) => acc.Union(s.Box));
                    const double eps = 1e-6;
                    bool inBand = band is null || (box.MaxZ > band.Value.Low + eps && box.MinZ < band.Value.High - eps);
                    item = solids.Count == 0 || !inBand ? null
                        : new Item { Key = key, Solids = solids, Box = box, Info = Info(part, e, allParameters: false) };
                    cache[key] = item;
                }
                if (item is not null) items.Add(item);
            }
        }
        return items;
    }

    /// <summary>The heights between a level of the host model and the next one above it, in host coordinates.</summary>
    static (double Low, double High) LevelBand(Document doc, string levelName)
    {
        List<Level> levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
        int i = levels.FindIndex(l => string.Equals(l.Name, levelName, StringComparison.OrdinalIgnoreCase));
        if (i < 0) throw new ArgumentException($"The model has no level named '{levelName}'.");
        return (levels[i].ProjectElevation, i + 1 < levels.Count ? levels[i + 1].ProjectElevation : double.MaxValue);
    }

    static void SwitchOff(Document doc, Transaction transaction, IReadOnlyList<GeometryExclusion> exclusions,
        HashSet<string> testCategories, bool hasLinks, List<string> warnings)
    {
        List<GeometryExclusion> byParameter = exclusions.Where(x => x.Parameter is not null).ToList();
        if (byParameter.Count == 0) return;
        string names = string.Join(", ", byParameter.Select(x => x.Parameter));
        if (doc.IsReadOnly || doc.IsWorkshared)
        {
            // Changing a parameter in a workshared model borrows the element from the central model.
            // Whether a rolled-back change does it too has to be checked before this is allowed.
            warnings.Add($"The exclusions by parameter ({names}) were not applied: the model is {(doc.IsReadOnly ? "read-only" : "workshared")}. Solids switched on by these parameters were checked like any other.");
            return;
        }
        transaction.Start();
        var types = new HashSet<ElementId>();
        foreach (GeometryExclusion x in byParameter)
        {
            var categories = x.Category is null ? testCategories : NameSet(new[] { x.Category });
            foreach (Element e in ElementsOf(doc, categories))
            {
                SetYesNo(e, x.Parameter!, 0);
                ElementId typeId = e.GetTypeId();
                if (typeId != ElementId.InvalidElementId && types.Add(typeId) && doc.GetElement(typeId) is Element type)
                    SetYesNo(type, x.Parameter!, 0);
            }
        }
        doc.Regenerate();
        if (hasLinks)
            warnings.Add($"The exclusions by parameter ({names}) work in the host model only. In linked models the solids are left out where the parameter is off.");
    }

    static bool SetYesNo(Element e, string parameterName, int value)
    {
        Parameter? p = e.LookupParameter(parameterName);
        if (p is null || p.IsReadOnly || !IsYesNo(p) || p.AsInteger() == value) return false;
        try { return p.Set(value); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; }
    }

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
            result.AddRange(SwitchedParts(doc, parts[0], category));
        }
        return result;
    });

    /// <summary>
    /// The yes/no parameters of a category that add or remove solids. Found by trying: each parameter
    /// is flipped on one element inside a transaction that is rolled back, and the volume is compared.
    /// </summary>
    static List<GeometryPart> SwitchedParts(Document doc, ModelPart host, string category)
    {
        var found = new List<GeometryPart>();
        if (doc.IsReadOnly || doc.IsWorkshared) return found;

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

    static double Volume(ModelPart host, Element? e) => e is null ? 0 : Solids.Of(host, e).Sum(s => s.Volume);

    // ---- view ------------------------------------------------------------

    public void Show(IReadOnlyList<ElementRef> elements, bool sectionBox) => _bridge.Run(app =>
    {
        Document doc = ActiveDoc(app);
        UIDocument ui = app.ActiveUIDocument;
        List<ModelPart> parts = Parts(doc, true);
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
        if (box.IsEmpty) throw new InvalidOperationException("None of these elements is in the model any more. Run the test again.");

        View3D view;
        using (var transaction = new Transaction(doc, "Clash-MCP: vista"))
        {
            transaction.Start();
            view = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>()
                       .FirstOrDefault(v => !v.IsTemplate && v.Name == ViewName) ?? CreateView(doc);
            if (sectionBox)
            {
                const double margin = 1.5; // feet, about half a metre around the elements
                view.IsSectionBoxActive = true;
                view.SetSectionBox(new BoundingBoxXYZ
                {
                    Min = new XYZ(box.MinX - margin, box.MinY - margin, box.MinZ - margin),
                    Max = new XYZ(box.MaxX + margin, box.MaxY + margin, box.MaxZ + margin),
                });
            }
            else view.IsSectionBoxActive = false;
            transaction.Commit();
        }

        ui.ActiveView = view;
        ui.Selection.SetElementIds(hostIds);
        if (hostIds.Count > 0) ui.ShowElements(hostIds);
        else ui.GetOpenUIViews().FirstOrDefault(v => v.ViewId == view.Id)?.ZoomToFit();
    });

    static View3D CreateView(Document doc)
    {
        ViewFamilyType type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
            .First(t => t.ViewFamily == ViewFamily.ThreeDimensional);
        View3D view = View3D.CreateIsometric(doc, type.Id);
        view.Name = ViewName;
        return view;
    }
}
