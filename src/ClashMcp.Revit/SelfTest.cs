using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashMcp.Core;

namespace ClashMcp.Revit;

/// <summary>
/// Checks, on this computer and in the open model, that the program does what it must. It draws a few
/// blocks and cable trays far from the model, searches them, jumps over an obstacle, moves a run,
/// changes a size, a type, a family and a parameter, undoes each of those changes as the history
/// does, colours a view, saves the view of a group with the phase of the project and writes a report
/// in PDF; it compares each result with what it has to be, and undoes everything: the model is not changed.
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
                passed &= Views(doc, report);
                passed &= Families(doc, report);
                passed &= Report(doc, report);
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
        Autodesk.Revit.DB.Electrical.CableTray? first = null, second = null, side = null;
        ElementId beam = ElementId.InvalidElementId, low = ElementId.InvalidElementId, corner = ElementId.InvalidElementId;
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
        Step("passerella laterale unita con una curva", () =>
        {
            if (second is null) return;
            using var t = new Transaction(doc, "Clash-MCP: autoprova, curva");
            t.Start();
            // At the far end of the second tray a tray goes off sideways, joined by a bend: undoing a jump must join it again.
            side = Autodesk.Revit.DB.Electrical.CableTray.Create(doc, trayType.Id, new XYZ(Far + 30, Far + 120, z), new XYZ(Far + 30, Far + 130, z), level.Id);
            corner = doc.Create.NewElbowFitting(RevitModelSource.EndAt(second, new XYZ(Far + 30, Far + 120, z)), RevitModelSource.EndAt(side, new XYZ(Far + 30, Far + 120, z))).Id;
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
            double before = ((LocationCurve)two.Location).Curve.Length;
            BypassResult made = RevitModelSource.BuildBypass(doc, request);
            Check(made.Fittings.All(id => doc.GetElement(new ElementId(id)) is Element f && RevitModelSource.EndConnectors(f).All(c => c.IsConnected)),
                "anche così lo scavallo resta unito");

            // Undone as the history does it: the new pieces go, the tray is whole again and joined to the bend.
            UndoData undo = made.Undo ?? throw new InvalidOperationException("lo scavallo non ha detto come annullarlo");
            Check(RevitModelSource.CheckUndoIn(doc, undo).Missing.Count == 0, "lo scavallo si può annullare: ci sono tutti i suoi elementi");
            using (var t = new Transaction(doc, "Clash-MCP: autoprova, annullamento dello scavallo"))
            {
                t.Start();
                UndoResult back = RevitModelSource.UndoIn(doc, undo);
                t.Commit();
                Check(back.Reconnect.Count == 0, "dopo l'annullamento non resta niente da ricollegare a mano");
            }
            double after = ((LocationCurve)two.Location).Curve.Length;
            Check(Math.Abs(after - before) * FeetToMm < 1, $"annullato lo scavallo, la passerella torna lunga {before * FeetToMm:0} mm (ora {after * FeetToMm:0})");
            Check(made.Segments.Concat(made.Fittings).All(id => doc.GetElement(new ElementId(id)) is null), "i tratti e i raccordi dello scavallo non ci sono più");
            Check(doc.GetElement(corner) is Element bend && RevitModelSource.EndConnectors(bend).All(c => c.IsConnected), "la curva in fondo è di nuovo unita alla passerella");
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

            var moved = (LocationCurve)doc.GetElement(new ElementId(built.Segments[1])).Location;
            double high = moved.Curve.GetEndPoint(0).Z;
            using var back = new Transaction(doc, "Clash-MCP: autoprova, annullamento dello spostamento");
            back.Start();
            RevitModelSource.UndoIn(doc, new UndoData { Kind = "move", Moved = all.ToList(), DzMm = -100 });
            back.Commit();
            double low2 = ((LocationCurve)doc.GetElement(new ElementId(built.Segments[1])).Location).Curve.GetEndPoint(0).Z;
            Check(Math.Abs((high - low2) * FeetToMm - 100) < 1, "annullato lo spostamento, il tratto torna giù di 100 mm");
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

            using var back = new Transaction(doc, "Clash-MCP: autoprova, annullamento della sostituzione");
            back.Start();
            RevitModelSource.UndoIn(doc, typed.Undo!);
            RevitModelSource.UndoIn(doc, sized.Undo!);
            back.Commit();
            double again = two.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.AsDouble() ?? 0;
            Check(two.GetTypeId().Value == trayType.Id.Value && Math.Abs(again - width) * FeetToMm < 1,
                $"annullate le due sostituzioni, tornano il tipo e la larghezza di {width * FeetToMm:0} mm");
        });

        Step("scrittura di un parametro", () =>
        {
            using var t = new Transaction(doc, "Clash-MCP: autoprova, parametro");
            t.Start();
            Parameter? comments = one.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
            string old = comments?.AsString() ?? "";
            ParameterUndoItem? before = comments is null ? null : RevitModelSource.ValueOf(one.Id.Value, comments);
            bool written = comments is not null && RevitModelSource.WriteText(comments, "autoprova Clash-MCP");
            Check(written && comments!.AsString() == "autoprova Clash-MCP", "un valore di testo viene scritto sul parametro");
            if (comments is not null && before is not null)
            {
                string name = comments.Definition.Name;
                RevitModelSource.UndoIn(doc, new UndoData { Kind = "parameter", Parameter = name, Values = new() { before } });
                Check((comments.AsString() ?? "") == old, "annullato il cambio, il parametro torna com'era");
            }
            t.Commit();
        });

        report.AppendLine();
        report.AppendLine("Il modello non è stato modificato.");
        return ok;
    }

    static (StringBuilder Report, Func<bool> Ok, Action<bool, string> Check, Action<string, Action> Step) Section(StringBuilder report, string title)
    {
        report.AppendLine();
        report.AppendLine(title);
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
        return (report, () => ok, Check, Step);
    }

    /// <summary>The view of the register: phase, cut, colours, and the saved view of a group.</summary>
    static bool Views(Document doc, StringBuilder report)
    {
        var (_, ok, check, step) = Section(report, "Viste:");
        View3D? view = null;
        ElementId blockId = ElementId.InvalidElementId;
        step("vista con la fase del progetto", () =>
        {
            using var t = new Transaction(doc, "Clash-MCP: autoprova, vista");
            t.Start();
            blockId = Block(doc, new ElementId(BuiltInCategory.OST_GenericModel), Far + 60, Far, 10, Far + 61, Far + 1, 11);
            view = RevitModelSource.CreateView(doc, "Clash-MCP autoprova " + Guid.NewGuid().ToString("N")[..6]);
            RevitModelSource.MatchPhase(doc, view, true);
            t.Commit();
            (ElementId Phase, ElementId Filter)? wanted = doc.ActiveView is View active && active.Id.Value != view.Id.Value ? RevitModelSource.PhaseOf(active) : null;
            if (wanted is (ElementId phase, ElementId filter))
                check(view.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId()?.Value == phase.Value &&
                      view.get_Parameter(BuiltInParameter.VIEW_PHASE_FILTER)?.AsElementId()?.Value == filter.Value,
                      "la vista nuova prende fase e filtro delle fasi della vista aperta");
            else report.AppendLine("saltato: la vista aperta non ha una fase; apri una pianta e rilancia per provarlo");
        });

        step("taglio e colori", () =>
        {
            if (view is null) return;
            using var t = new Transaction(doc, "Clash-MCP: autoprova, colori");
            t.Start();
            (Box box, List<ElementId> ids) = RevitModelSource.Frame(Parts(doc), new[] { new ElementRef("", blockId.Value) });
            RevitModelSource.Cut(view, box);
            ElementId? solid = RevitModelSource.SolidFill(doc);
            view.SetElementOverrides(blockId, RevitModelSource.Colored(new Color(220, 30, 30), solid));
            t.Commit();
            check(view.IsSectionBoxActive && ids.Count == 1, "la vista viene tagliata intorno all'elemento");
            check(solid is not null, "il riempimento pieno per i colori c'è nel modello");
            Color? got = view.GetElementOverrides(blockId).SurfaceForegroundPatternColor;
            check(got is { IsValid: true } && got.Red == 220 && got.Green == 30 && got.Blue == 30, "l'elemento viene colorato di rosso nella vista");
        });

        step("vista salvata di un gruppo", () =>
        {
            string name = "Clash-MCP autoprova gruppo " + Guid.NewGuid().ToString("N")[..6];
            var group = new GroupView { Name = name, Elements = { new ElementRef("", blockId.Value) } };
            using var t = new Transaction(doc, "Clash-MCP: autoprova, viste dei gruppi");
            t.Start();
            GroupViewResult first = RevitModelSource.SaveViewsIn(doc, new[] { group }).Single();
            GroupViewResult second = RevitModelSource.SaveViewsIn(doc, new[] { group }).Single();
            t.Commit();
            int count = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().Count(v => v.Name == name);
            check(first.Outcome == "created" && second.Outcome == "updated" && count == 1, $"la vista del gruppo viene creata, poi aggiornata senza doppioni ({first.Outcome}, {second.Outcome}, {count})");
        });
        return ok();
    }

    static List<ModelPart> Parts(Document doc) => new() { new ModelPart(doc, Transform.Identity, "") };

    /// <summary>An element changed into a family of another category, and back as the history does it.</summary>
    static bool Families(Document doc, StringBuilder report)
    {
        var (_, ok, check, step) = Section(report, "Sostituzione con un'altra famiglia:");
        step("famiglia di un'altra categoria", () =>
        {
            List<FamilySymbol> free = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Where(s => s.Family?.FamilyPlacementType == FamilyPlacementType.OneLevelBased && s.Category is not null).ToList();
            FamilySymbol? from = free.FirstOrDefault();
            FamilySymbol? to = from is null ? null : free.FirstOrDefault(s => s.Category!.Id.Value != from.Category!.Id.Value);
            Level? level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).FirstOrDefault();
            if (from is null || to is null || level is null)
            {
                report.AppendLine("saltato: nel modello non ci sono due famiglie a punto di categorie diverse");
                return;
            }
            using var t = new Transaction(doc, "Clash-MCP: autoprova, famiglia");
            t.Start();
            if (!from.IsActive) { from.Activate(); doc.Regenerate(); }
            FamilyInstance placed = doc.Create.NewFamilyInstance(new XYZ(Far + 80, Far, level.Elevation), from, level, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
            doc.Regenerate();
            var swapped = new ReplaceResult();
            RevitModelSource.ChangeAll(doc, new List<Element> { placed }, new ReplaceRequest { Ids = { placed.Id.Value }, TypeId = to.Id.Value }, swapped);
            long made = swapped.Undo?.Replaced?.SingleOrDefault()?.Id ?? 0;
            Element? now = made == 0 ? null : doc.GetElement(new ElementId(made));
            check(swapped.NewIds.Count == 1 && now?.Category?.Id.Value == to.Category!.Id.Value, $"l'elemento diventa «{to.Category!.Name}» con un ID nuovo");
            UndoResult back = RevitModelSource.UndoIn(doc, swapped.Undo!);
            long again = back.NewIds.Select(s => long.TryParse(s.Split('→').Last().Trim(), out long n) ? n : 0).SingleOrDefault();
            check(again > 0 && doc.GetElement(new ElementId(again))?.Category?.Id.Value == from.Category!.Id.Value,
                $"annullata la sostituzione, torna un elemento «{from.Category!.Name}»");
            t.Commit();
        });
        return ok();
    }

    /// <summary>A report in PDF, with a picture of a view when the program can take one here.</summary>
    static bool Report(Document doc, StringBuilder report)
    {
        var (_, ok, check, step) = Section(report, "Verbale:");
        step("verbale in PDF", () =>
        {
            View3D? view = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => !v.IsTemplate && v.Name.StartsWith("Clash-MCP autoprova"));
            ViewImage? picture = view is null ? null : RevitModelSource.Picture(doc, view, ImageKind.Jpeg);
            var data = new ReportData { Title = "Autoprova", Model = doc.Title, Author = "autoprova", At = DateTime.Now };
            data.Groups.Add(new ReportGroup { Label = "Blocco di prova", Test = "autoprova", Count = 1, Worst = Severity.Major, Picture = picture?.Data, Models = { doc.Title } });
            byte[] pdf = ReportPdf.Write(data);
            string text = Encoding.Latin1.GetString(pdf);
            check(text.StartsWith("%PDF-1.4") && text.TrimEnd().EndsWith("%%EOF"), $"il verbale in PDF viene scritto ({pdf.Length / 1024} kB)");
            if (picture is null) report.AppendLine("nota   l'immagine della vista non si prende durante l'autoprova; nel verbale vero sì");
            else check(text.Contains("/Subtype /Image"), "l'immagine della vista entra nel PDF");
        });
        return ok();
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
