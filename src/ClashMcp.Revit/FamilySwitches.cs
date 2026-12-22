using Autodesk.Revit.DB;

namespace ClashMcp.Revit;

/// <summary>
/// Recognises, inside an element, the solids that a yes/no parameter of its family shows and
/// hides, without changing the model. Needed where the parameter cannot be switched off for the
/// time of a search: workshared models, where a change borrows the element, and linked models.
///
/// It opens the family in memory, reads which forms have their visibility tied to a parameter,
/// and remembers where each of them sits for every type of the family. A solid of an element is
/// recognised when its position and volume, brought back to family coordinates, match one of them.
/// A solid whose size depends on instance parameters does not match and is checked like any
/// other: the method can miss, it cannot hide a real object by mistake beyond that tolerance.
/// </summary>
public sealed class FamilySwitches
{
    sealed record Form(string Parameter, XYZ Centre, double Volume);

    const double PositionTolerance = 0.02; // feet, about 6 mm
    const double VolumeTolerance = 0.02;   // 2 %

    // (document, family id) -> type name -> forms
    readonly Dictionary<(Document, long), Dictionary<string, List<Form>>> _families = new();

    public int FamiliesInspected => _families.Count(f => f.Value.Count > 0);
    public int SolidsRecognised { get; private set; }

    /// <summary>The names of the parameters found so far, each with the volume of what it switches.</summary>
    public IEnumerable<(string Parameter, double Volume)> Found(Document doc, FamilyInstance instance)
    {
        List<Form>? forms = FormsOf(doc, instance);
        return forms is null ? Enumerable.Empty<(string, double)>()
            : forms.GroupBy(f => f.Parameter, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Sum(f => f.Volume)));
    }

    /// <summary>
    /// Opens the family of the element and reads its switched forms. Must be called while no
    /// transaction is open in the document; later look-ups only use what was read here.
    /// </summary>
    public void Inspect(Document doc, Element element)
    {
        if (element is not FamilyInstance instance) return;
        Family? family = instance.Symbol?.Family;
        if (family is null) return;
        (Document, long) key = (doc, family.Id.Value);
        if (_families.ContainsKey(key)) return;
        _families[key] = Read(doc, family);
    }

    static Dictionary<string, List<Form>> Read(Document doc, Family family)
    {
        var byType = new Dictionary<string, List<Form>>(StringComparer.Ordinal);
        Document? editor = null;
        try
        {
            if (!family.IsEditable || family.IsInPlace) return byType;
            editor = doc.EditFamily(family);
            FamilyManager manager = editor.FamilyManager;
            var switched = new List<(GenericForm Form, string Parameter)>();
            foreach (GenericForm form in new FilteredElementCollector(editor).OfClass(typeof(GenericForm)).Cast<GenericForm>())
            {
                Parameter? visible = form.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM);
                string? name = visible is null ? null : manager.GetAssociatedFamilyParameter(visible)?.Definition?.Name;
                if (!string.IsNullOrEmpty(name)) switched.Add((form, name));
            }
            if (switched.Count == 0) return byType;

            using var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = true };
            using var transaction = new Transaction(editor, "Clash-MCP");
            transaction.Start();
            foreach (FamilyType type in manager.Types)
            {
                manager.CurrentType = type;
                editor.Regenerate();
                var forms = new List<Form>();
                foreach ((GenericForm form, string parameter) in switched)
                {
                    GeometryElement? geometry = form.get_Geometry(options);
                    if (geometry is null) continue;
                    foreach (GeometryObject o in geometry)
                        if (o is Solid solid && solid.Faces.Size > 0 && solid.Volume > Solids.Dust)
                            forms.Add(new Form(parameter, solid.ComputeCentroid(), solid.Volume));
                }
                byType[type.Name ?? ""] = forms;
            }
            transaction.RollBack();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            byType.Clear(); // a family Revit will not open is treated as having no switched forms
        }
        finally
        {
            try { editor?.Close(false); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { }
        }
        return byType;
    }

    List<Form>? FormsOf(Document doc, FamilyInstance instance)
    {
        FamilySymbol? symbol = instance.Symbol;
        if (symbol?.Family is null) return null;
        if (!_families.TryGetValue((doc, symbol.Family.Id.Value), out Dictionary<string, List<Form>>? byType)) return null;
        return byType.TryGetValue(symbol.Name ?? "", out List<Form>? forms) ? forms : null;
    }

    /// <summary>The parameter that switches this solid of the element, or null. The solid is in the coordinates of its document.</summary>
    public string? ParameterOf(Document doc, Element element, Solid solid)
    {
        if (element is not FamilyInstance instance) return null;
        List<Form>? forms = FormsOf(doc, instance);
        if (forms is null || forms.Count == 0) return null;
        XYZ centre = instance.GetTotalTransform().Inverse.OfPoint(solid.ComputeCentroid());
        double volume = solid.Volume;
        foreach (Form form in forms)
        {
            if (centre.DistanceTo(form.Centre) > PositionTolerance) continue;
            if (Math.Abs(volume - form.Volume) > VolumeTolerance * form.Volume) continue;
            SolidsRecognised++;
            return form.Parameter;
        }
        return null;
    }
}
