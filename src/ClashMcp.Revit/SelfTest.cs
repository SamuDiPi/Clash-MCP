using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashMcp.Core;

namespace ClashMcp.Revit;

/// <summary>
/// Checks, on this computer and in the open model, that the search finds what it must. It draws a
/// few blocks far from the model, searches them, compares the result with what geometry says it
/// has to be, and undoes everything: the model is not changed.
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class SelfTestCommand : IExternalCommand
{
    const double Far = 5000;            // feet from the origin, away from any real element
    const double CubicFeetToCm3 = 28316.846592;

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        Document? doc = commandData.Application.ActiveUIDocument?.Document;
        if (doc is null || doc.IsFamilyDocument || doc.IsReadOnly)
        {
            message = "Apri un progetto modificabile per eseguire l'autoprova.";
            return Result.Failed;
        }

        var report = new StringBuilder();
        bool passed;
        using (var transaction = new Transaction(doc, "Clash-MCP: autoprova"))
        {
            transaction.Start();
            try
            {
                passed = Run(doc, report);
            }
            catch (Exception e)
            {
                passed = false;
                report.AppendLine("Errore: " + e.Message);
                report.AppendLine(e.GetType().FullName);
                Log.Error("autoprova", e);
            }
            finally
            {
                transaction.RollBack();
            }
        }

        Log.Write((passed ? "autoprova superata" : "autoprova NON superata") + Environment.NewLine + report.ToString().TrimEnd());

        new TaskDialog("Clash-MCP")
        {
            MainInstruction = passed ? "Autoprova superata" : "Autoprova NON superata",
            MainContent = report + (passed ? "" : "\nManda a chi segue il progetto il file del diario: lo trovi con il pulsante Diario."),
        }.Show();
        return Result.Succeeded;
    }

    static bool Run(Document doc, StringBuilder report)
    {
        var categoryId = new ElementId(BuiltInCategory.OST_GenericModel);

        // A long bar along x, 0.2 x 0.2 feet in section.
        ElementId bar = Block(doc, categoryId, Far, Far - 0.1, 10.0, Far + 20, Far + 0.1, 10.2);
        // Five posts the bar goes through: each shares 0.5 x 0.2 x 0.2 = 0.02 cubic feet with it.
        var posts = new List<ElementId>();
        for (int i = 0; i < 5; i++)
            posts.Add(Block(doc, categoryId, Far + 2 + 3 * i, Far - 1, 9, Far + 2.5 + 3 * i, Far + 1, 11));
        // A block that only touches the bar from above: no shared volume.
        ElementId touching = Block(doc, categoryId, Far + 16, Far - 0.1, 10.2, Far + 17, Far + 0.1, 11);
        // A block nowhere near.
        ElementId away = Block(doc, categoryId, Far + 40, Far, 10, Far + 41, Far + 1, 11);
        doc.Regenerate();

        var test = new TestDefinition
        {
            Name = "autoprova",
            CategoriesA = { BuiltInCategory.OST_GenericModel.ToString() }, // by code: also checks that codes are understood
            CategoriesB = { BuiltInCategory.OST_GenericModel.ToString() },
            IncludeLinks = false,
        };
        SearchResult found = RevitModelSource.Search(doc, test, new SearchOptions(), null);

        var mine = new HashSet<long>(posts.Select(p => p.Value)) { bar.Value, touching.Value, away.Value };
        List<RawClash> ours = found.Clashes.Where(c => mine.Contains(c.A.Id) && mine.Contains(c.B.Id)).ToList();

        bool ok = true;
        void Check(bool condition, string what)
        {
            report.AppendLine((condition ? "bene   " : "ERRORE ") + what);
            ok &= condition;
        }

        List<RawClash> throughBar = ours.Where(c => c.A.Id == bar.Value || c.B.Id == bar.Value).ToList();
        Check(throughBar.Count == 5, $"la barra interferisce con 5 montanti (trovati {throughBar.Count})");
        Check(ours.Count == 5, $"nessun'altra interferenza tra i blocchi di prova (trovate {ours.Count - throughBar.Count})");
        const double expected = 0.02 * CubicFeetToCm3;
        Check(throughBar.Count > 0 && throughBar.All(c => Math.Abs(c.VolumeCm3 - expected) < expected * 0.01),
            $"volume condiviso di {expected:0} cm3 per ognuna (trovati: {string.Join(", ", throughBar.Select(c => c.VolumeCm3.ToString("0")))})");
        Check(ours.All(c => c.Verified), "tutte verificate con l'intersezione esatta");
        Check(!ours.Any(c => c.A.Id == touching.Value || c.B.Id == touching.Value), "il blocco che tocca soltanto non conta come interferenza");
        Check(ours.All(c => c.A.CategoryCode == "OST_GenericModel"), "il codice della categoria viene letto");
        Check(ours.All(c => c.A.Part is null && c.B.Part is null), "i blocchi risultano come corpo dell'elemento");
        report.AppendLine();
        report.AppendLine("Il modello non è stato modificato.");
        return ok;
    }

    /// <summary>A box with the given corners, as an element of the given category.</summary>
    static ElementId Block(Document doc, ElementId categoryId, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        XYZ a = new(x0, y0, z0), b = new(x1, y0, z0), c = new(x1, y1, z0), d = new(x0, y1, z0);
        CurveLoop bottom = CurveLoop.Create(new List<Curve>
        {
            Line.CreateBound(a, b), Line.CreateBound(b, c), Line.CreateBound(c, d), Line.CreateBound(d, a),
        });
        Solid solid = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { bottom }, XYZ.BasisZ, z1 - z0);
        DirectShape shape = DirectShape.CreateElement(doc, categoryId);
        shape.SetShape(new List<GeometryObject> { solid });
        return shape.Id;
    }
}
