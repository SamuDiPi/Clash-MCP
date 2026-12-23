using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashMcp.Core;

namespace ClashMcp.Revit;

/// <summary>
/// Checks, on this computer and in the open model, that the program does what it must. It draws a few
/// blocks and cable trays far from the model, searches them, jumps over an obstacle, moves a run,
/// changes a size, a type and a parameter, compares each result with what it has to be, and undoes
/// everything: the model is not changed.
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
        // Every step is a change of its own inside one group, and the whole group is undone at the end.
        using (var group = new TransactionGroup(doc, "Clash-MCP: autoprova"))
        {
            group.Start();
            try
            {
                using (var transaction = new Transaction(doc, "Clash-MCP: autoprova, ricerca"))
                {
                    transaction.Start();
                    passed = Run(doc, report);
                    transaction.Commit();
                }
                passed &= Trays(doc, report);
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
                if (group.HasStarted()) group.RollBack();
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
        return ok;
    }

    const double FeetToMm = 304.8;

    /// <summary>
    /// Jumps, moves and changes on cable trays drawn for the purpose, with the first type of tray of the
    /// model. Each step is checked on its own: one that fails does not stop the others.
    /// </summary>
    static bool Trays(Document doc, StringBuilder report)
    {
        report.AppendLine();
        report.AppendLine("Passerelle:");
        bool ok = true;
        void Check(bool condition, string what)
        {
            report.AppendLine((condition ? "bene   " : "ERRORE ") + what);
            ok &= condition;
        }
        void Step(string what, Action action)
        {
            try { action(); }
            catch (Exception e)
            {
                Check(false, $"{what}: {e.Message}");
                Log.Error("autoprova, " + what, e);
            }
        }

        var trayType = new FilteredElementCollector(doc).OfClass(typeof(Autodesk.Revit.DB.Electrical.CableTrayType)).FirstOrDefault() as ElementType;
        Level? level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).FirstOrDefault();
        if (trayType is null || level is null)
        {
            report.AppendLine("saltato: nel modello non c'è un tipo di passerella o un livello. Il resto è stato provato.");
            report.AppendLine();
            report.AppendLine("Il modello non è stato modificato.");
            return true;
        }

        double z = level.Elevation + 10;
        var block = new ElementId(BuiltInCategory.OST_GenericModel);
        Autodesk.Revit.DB.Electrical.CableTray? first = null, second = null;
        ElementId beam = ElementId.InvalidElementId, low = ElementId.InvalidElementId;
        Step("creazione delle passerelle di prova", () =>
        {
            using var t = new Transaction(doc, "Clash-MCP: autoprova, passerelle");
            t.Start();
            // Two straight trays 30 feet long, each crossed in the middle by a block a foot high.
            first = Autodesk.Revit.DB.Electrical.CableTray.Create(doc, trayType.Id, new XYZ(Far, Far + 100, z), new XYZ(Far + 30, Far + 100, z), level.Id);
            second = Autodesk.Revit.DB.Electrical.CableTray.Create(doc, trayType.Id, new XYZ(Far, Far + 120, z), new XYZ(Far + 30, Far + 120, z), level.Id);
            beam = Block(doc, block, Far + 14.75, Far + 97, z - 0.5, Far + 15.25, Far + 103, z + 0.5);
            low = Block(doc, block, Far + 14.75, Far + 117, z - 0.5, Far + 15.25, Far + 123, z + 0.5);
            t.Commit();
        });
        if (first is null || second is null) return false;
        Autodesk.Revit.DB.Electrical.CableTray one = first, two = second;

        BypassResult? built = null;
        Step("scavallo con distanza dall'ostacolo", () =>
        {
            var request = new BypassRequest
            {
                Id = one.Id.Value, Obstacle = new ElementRef("", beam.Value), Direction = "over", ClearanceMm = 100, MarginMm = 100, AngleDeg = 45,
            };
            RevitModelSource.Jump plan = RevitModelSource.JumpOf(doc, request);
            double half = (one.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.AsDouble() ?? 0) / 2;
            double needed = z + 0.5 + 100 / FeetToMm + half;
            Check(plan.B.Z >= needed - 1e-6, $"lo scostamento calcolato passa sopra l'ostacolo a 100 mm (tratto scostato a {(plan.B.Z - z) * FeetToMm:0} mm sopra l'asse)");
            built = RevitModelSource.BuildBypass(doc, request);
            Check(built.Segments.Count == 4 && built.Fittings.Count == 4, $"4 tratti e 4 raccordi (fatti {built.Segments.Count} e {built.Fittings.Count})");
            Check(built.Fittings.All(id => doc.GetElement(new ElementId(id)) is Element f && RevitModelSource.EndConnectors(f).All(c => c.IsConnected)),
                "lo scavallo è unito: ogni raccordo è collegato dalle due parti");
        });

        Step("scavallo con scostamento troppo piccolo", () =>
        {
            var request = new BypassRequest { Id = two.Id.Value, Obstacle = new ElementRef("", low.Value), DzMm = 20, MarginMm = 100, AngleDeg = 45 };
            RevitModelSource.Jump plan = RevitModelSource.JumpOf(doc, request);
            Check(plan.Plan.RequestedRiseMm is not null && plan.Plan.RiseMm >= plan.Plan.MinRiseMm,
                $"uno scostamento di 20 mm viene alzato al minimo per i raccordi ({plan.Plan.RiseMm:0} mm)");
            BypassResult made = RevitModelSource.BuildBypass(doc, request);
            Check(made.Fittings.All(id => doc.GetElement(new ElementId(id)) is Element f && RevitModelSource.EndConnectors(f).All(c => c.IsConnected)),
                "anche così lo scavallo resta unito");
        });

        Step("spostamento insieme", () =>
        {
            if (built is null) { report.AppendLine("saltato: serve lo scavallo di prima"); return; }
            MoveSet set = RevitModelSource.Gather(doc, new[] { new ElementRef("", built.Segments[1]) }, 0, 0, 100, "connected", 500);
            var all = set.All().ToHashSet();
            Check(built.Fittings.All(all.Contains), $"spostando un tratto si prendono i raccordi collegati ({all.Count} elementi)");
            using var t = new Transaction(doc, "Clash-MCP: autoprova, spostamento");
            t.Start();
            ElementTransformUtils.MoveElements(doc, all.Select(id => new ElementId(id)).ToList(), new XYZ(0, 0, 100 / FeetToMm));
            t.Commit();
            Check(built.Fittings.All(id => doc.GetElement(new ElementId(id)) is Element f && RevitModelSource.EndConnectors(f).All(c => c.IsConnected)),
                "dopo lo spostamento i raccordi sono ancora collegati");
        });

        Step("cambio di misura e di tipo", () =>
        {
            double width = two.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? 0;
            using var t = new Transaction(doc, "Clash-MCP: autoprova, sostituzione");
            t.Start();
            var sized = new ReplaceResult();
            RevitModelSource.ChangeAll(doc, new List<Element> { two }, new ReplaceRequest { Ids = { two.Id.Value }, WidthMm = Math.Round(width * FeetToMm) + 100 }, sized);
            double now = two.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? 0;
            Check(sized.Changed.Count == 1 && Math.Abs((now - width) * FeetToMm - 100) < 1, $"la larghezza passa da {width * FeetToMm:0} a {now * FeetToMm:0} mm");
            ElementType copy = trayType.Duplicate("Clash-MCP autoprova " + Guid.NewGuid().ToString("N")[..6]);
            var typed = new ReplaceResult();
            RevitModelSource.ChangeAll(doc, new List<Element> { two }, new ReplaceRequest { Ids = { two.Id.Value }, TypeId = copy.Id.Value }, typed);
            Check(two.GetTypeId().Value == copy.Id.Value, "il tipo viene cambiato");
            t.Commit();
        });

        Step("scrittura di un parametro", () =>
        {
            using var t = new Transaction(doc, "Clash-MCP: autoprova, parametro");
            t.Start();
            Parameter? comments = one.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            bool written = comments is not null && RevitModelSource.WriteText(comments, "autoprova Clash-MCP");
            Check(written && comments!.AsString() == "autoprova Clash-MCP", "un valore di testo viene scritto sul parametro");
            t.Commit();
        });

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
