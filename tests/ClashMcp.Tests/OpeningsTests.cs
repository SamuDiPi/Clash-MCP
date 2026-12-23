using ClashMcp.Core;
using Xunit;
using static ClashMcp.Tests.Make;

namespace ClashMcp.Tests;

public class OpeningsTests
{
    static ElementInfo Of(long id, string code, double? size = null, double? width = null, double? height = null)
    {
        ElementInfo e = El(id, code, size: size);
        e.CategoryCode = code;
        e.WidthMm = width;
        e.HeightMm = height;
        return e;
    }

    [Fact]
    public void Crossings_of_the_building_become_a_request_for_openings()
    {
        var (service, source, approver) = Service();
        ElementInfo beam = Of(1, "OST_StructuralFraming"), wall = Of(2, "OST_Walls"), slab = Of(3, "OST_Floors");
        ElementInfo pipe = Of(10, "OST_PipeCurves", 110), tray = Of(11, "OST_CableTray", 300, 300, 80), duct = Of(12, "OST_DuctCurves", 600),
                    socket = Of(13, "OST_ElectricalFixtures"), conduit = Of(14, "OST_Conduit", 25);
        source.Next = new()
        {
            Raw(pipe, beam), Raw(beam, tray), Raw(duct, wall), Raw(wall, tray), Raw(conduit, slab),
            Raw(socket, wall),   // not a line of an installation
            Raw(pipe, tray),     // not a crossing of the building
        };
        service.RunTest("pipes-beams", 10);

        // Without a margin only the sizes of the installations are given, and it is said.
        OpeningList plain = service.ListOpenings();
        Assert.Equal((5, 3), (plain.Total, plain.Hosts));
        Assert.Equal("structure", plain.Groups[0].HostKind);
        Assert.Equal(2, plain.Groups[0].Count);
        Assert.All(plain.Groups.SelectMany(g => g.Openings), o => Assert.Null(o.OpeningMm ?? o.OpeningWidthMm));
        Assert.Contains(plain.Notes, n => n.StartsWith("No margin"));
        Assert.Contains(plain.Notes, n => n.Contains("largest side")); // the duct, recorded without its two sides

        OpeningList list = service.ListOpenings("pipes-beams", 50);
        Opening round = list.Groups[0].Openings.Single(o => o.Through.Id == 10);
        Assert.Equal(("round", 110, 210), (round.Shape, round.SizeMm, round.OpeningMm));
        Opening rect = list.Groups[0].Openings.Single(o => o.Through.Id == 11);
        Assert.Equal(("rectangular", 400, 180), (rect.Shape, rect.OpeningWidthMm, rect.OpeningHeightMm));
        Assert.Equal(2, list.ByHostKind["structure"]);
        Assert.Equal(2, list.ByHostKind["wall"]);
        Assert.Equal(1, list.ByHostKind["floor"]);

        // A contact by construction is not a hole; an accepted crossing still is.
        (Rule rule, _) = service.ProposeRule(new Rule
        {
            Name = "Sottotraccia", Reason = "Il tubo sta nel massetto per costruzione.", Severity = Severity.Negligible,
            Conditions = { new Condition { Side = "a", Field = "categoryCode", Op = "eq", Value = "OST_Conduit" }, new Condition { Side = "b", Field = "categoryCode", Op = "eq", Value = "OST_Floors" } },
        }, "assistant");
        service.RequestRuleApproval(rule.Id);
        service.UpdateClashes(new[] { round.Key }, ClashStatus.Approved, null, null);
        OpeningList after = service.ListOpenings(null, 50);
        Assert.Equal(4, after.Total);
        Assert.False(after.ByHostKind.ContainsKey("floor"));
        Assert.Equal(ClashStatus.Approved, after.Groups[0].Openings.Single(o => o.Through.Id == 10).Status);

        (string path, int rows) = service.ExportOpenings("fori", null, 50);
        Assert.Equal(4, rows);
        string[] lines = File.ReadAllLines(path);
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("hostKind;hostId;", lines[0].TrimStart('\uFEFF'));
        Assert.Contains(";rectangular;300;300;80;;400;180;", string.Join("\n", lines));
        Assert.Throws<ArgumentException>(() => service.ListOpenings(null, -1));
        Assert.Throws<ArgumentException>(() => service.ListOpenings(null, 50, 0));
        Directory.Delete(source.Dir, true);
    }
}

public class MeetingTests
{
    static ElementInfo Of(long id, string code, double? size = null, string? rating = null)
    {
        ElementInfo e = El(id, code, size: size);
        e.CategoryCode = code;
        e.FireRating = rating;
        return e;
    }

    static Clash Hole(string key, ElementInfo host, ElementInfo through, double x, double y, double z) =>
        new() { Key = key, Test = "t", A = host, B = through, X = x, Y = y, Z = z, Status = ClashStatus.Active, Severity = Severity.Major };

    [Fact]
    public void Holes_close_to_each_other_become_a_slot_and_rated_elements_ask_for_sealing()
    {
        ElementInfo wall = Of(1, "OST_Walls", rating: "REI 120"), slab = Of(2, "OST_Floors");
        var clashes = new List<Clash>
        {
            // Three pipes in a row through the wall, 300 mm apart, and one far away.
            Hole("a", wall, Of(10, "OST_PipeCurves", 100), 1.0, 0, 3.0), Hole("b", wall, Of(11, "OST_PipeCurves", 100), 1.3, 0, 3.0),
            Hole("c", wall, Of(12, "OST_PipeCurves", 160), 1.6, 0, 3.1), Hole("d", wall, Of(13, "OST_PipeCurves", 100), 6.0, 0, 3.0),
            Hole("e", slab, Of(14, "OST_PipeCurves", 100), 0, 0, 0), Hole("f", slab, Of(15, "OST_PipeCurves", 100), 0.2, 0.3, 0),
        };
        OpeningList plain = Openings.From(clashes, 50);
        Assert.Equal((0, 4), (plain.Slots, plain.Sealings));
        Assert.Contains(plain.Notes, n => n.Contains("fire rating"));
        Assert.Equal("REI 120", plain.Groups.Single(g => g.HostKind == "wall").Host.FireRating);

        OpeningList merged = Openings.From(clashes, 50, 400);
        Assert.Equal(2, merged.Slots);
        OpeningGroup inWall = merged.Groups.Single(g => g.HostKind == "wall");
        OpeningSlot slot = Assert.Single(inWall.Slots!);
        Assert.Equal(new[] { "a", "b", "c" }, slot.Keys.OrderBy(k => k));
        Assert.Equal((860, 360), (slot.LengthMm, slot.WidthMm));   // 600 between the outer centres + 160 + margins; 100 in height + 160 + margins
        Assert.Null(inWall.Openings.Single(o => o.Key == "d").Slot);
        OpeningSlot inSlab = Assert.Single(merged.Groups.Single(g => g.HostKind == "floor").Slots!);
        Assert.Equal((500, 400), (inSlab.LengthMm, inSlab.WidthMm));
    }

    [Fact]
    public void A_rule_can_tell_a_rated_wall_and_a_test_can_ask_room_on_several_sides()
    {
        var (service, source, approver) = Service();
        Rule rated = BaseRules.All.Single(b => b.Code == "B23").ToRule();
        var through = new Clash { A = Of(1, "OST_CableTray"), B = Of(2, "OST_Walls", rating: "EI 60") };
        Assert.True(RuleEngine.Matches(rated, through));
        through.B.FireRating = null;
        Assert.False(RuleEngine.Matches(rated, through));

        TestDefinition saved = service.SaveTest(new TestDefinition
        {
            Name = "spazio-macchine", CategoriesA = { "Mechanical Equipment" }, CategoriesB = { "Pipes" }, Kind = "clearance", ClearanceMm = 800,
            ClearanceFaces = new() { "Front", "sides", "front" },
        });
        Assert.Equal(new[] { "front", "sides" }, saved.ClearanceFaces);
        Assert.Throws<ArgumentException>(() => service.SaveTest(new TestDefinition
        {
            Name = "x", CategoriesA = { "a" }, CategoriesB = { "b" }, Kind = "clearance", ClearanceMm = 800, ClearanceFaces = new() { "diagonal" },
        }));
        Assert.Contains(BaseRules.Tests, t => t.Kind == "clearance" && t.ClearanceFaces!.Contains("sides"));
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void The_report_for_the_meeting_is_one_page_with_numbers_decisions_and_pictures()
    {
        var (service, source, approver) = Service();
        ElementInfo beam = Of(1, "OST_StructuralFraming"), pipe = Of(10, "OST_PipeCurves", 110), tray = Of(11, "OST_CableTray", 300);
        source.Next = new() { Raw(pipe, beam), Raw(tray, beam), Raw(pipe, tray) };
        service.RunTest("pipes-beams", 10);
        service.ApplyBaseRules(new[] { "B20" }, "assistant");
        source.Picture = new byte[] { 1, 2, 3 };

        (string path, int groups, int pictures, _) = service.ExportReport("verbale", "Riunione <12>", null, snapshots: true, format: "html");
        Assert.EndsWith(".html", path);
        Assert.True(groups >= 1 && pictures >= 1);
        string html = File.ReadAllText(path);
        Assert.Contains("Riunione &lt;12&gt;", html);            // what comes from the model or the user is never written as markup
        Assert.Contains("interferenze aperte", html);
        Assert.Contains("Da decidere in riunione", html);
        Assert.Contains("[10]", html);                            // element ids, to find them in the model
        Assert.Contains("Richiesta fori", html);
        Assert.Contains("data:image/jpeg;base64,AQID", html);
        Assert.Contains("Modello di riferimento: <b>model</b>", html);
        Assert.DoesNotContain("<script", html);

        (string pdfPath, _, int none, int views) = service.ExportReport("verbale-senza", null, null, snapshots: false);
        Assert.Equal((0, 0), (none, views));
        Assert.EndsWith(".pdf", pdfPath);
        Assert.Throws<ArgumentException>(() => service.ExportReport("x", format: "docx"));
        Directory.Delete(source.Dir, true);
    }

    /// <summary>The smallest JPEG this writer accepts: the start marker and a frame of the given size.</summary>
    static byte[] Jpeg(int width, int height) => new byte[]
    {
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x03,
        1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1, 0xFF, 0xD9,
    };

    [Fact]
    public void The_report_is_a_pdf_with_the_model_of_reference_a_picture_of_each_clash_and_the_saved_views()
    {
        var (service, source, approver) = Service();
        ElementInfo beam = Of(1, "OST_StructuralFraming"), pipe = Of(10, "OST_PipeCurves", 110), tray = Of(11, "OST_CableTray", 300);
        beam.Document = "Strutture.rvt";
        source.Next = new() { Raw(pipe, beam), Raw(tray, beam), Raw(pipe, tray) };
        service.RunTest("pipes-beams", 10);
        service.RequestRuleApproval(service.ProposeRule(Rule(Severity.Critical, If("category", "eq", "OST_PipeCurves")), "assistant").Rule.Id);
        source.Picture = Jpeg(1200, 800);

        (string path, int groups, int pictures, int views) = service.ExportReport("riunione", "Riunione di coordinamento – è più chiaro", null, snapshots: true, saveViews: true);
        Assert.EndsWith(".pdf", path);
        byte[] pdf = File.ReadAllBytes(path);
        string text = System.Text.Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Contains("/Subtype /Image /Width 1200 /Height 800", text);
        Assert.Contains("/Encoding /WinAnsiEncoding", text);
        Assert.True(pictures >= 2, $"pictures {pictures}");
        Assert.True(groups >= 1 && views == groups);
        Assert.All(source.Views.Keys, n => Assert.StartsWith("Clash-MCP - ", n));
        Assert.All(source.Views.Keys, n => Assert.DoesNotContain("[", n));

        // Each place an object starts is where the table of the file says it does.
        int xref = int.Parse(text[(text.LastIndexOf("startxref\n") + 10)..].Split('\n')[0]);
        string[] table = text[xref..].Split('\n');
        int count = int.Parse(table[1].Split(' ')[1]);
        for (int i = 1; i < count; i++)
            Assert.StartsWith($"{i} 0 obj", text[int.Parse(table[2 + i][..10])..]);

        // Saved again, the same views are updated, never doubled.
        List<(GroupViewResult View, string Test, string Group, int Clashes)> again = service.SaveGroupViews(null, 15);
        Assert.All(again, v => Assert.Equal("updated", v.View.Outcome));
        Assert.Equal(groups, source.Views.Count);
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void The_pdf_writer_measures_and_wraps_italian_text()
    {
        Assert.Equal((byte)0xE8, PdfWriter.Code('è'));
        Assert.Equal((byte)0x96, PdfWriter.Code('–'));
        Assert.Equal((byte)'?', PdfWriter.Code('漢'));
        Assert.Equal(PdfWriter.Measure("a", 10), PdfWriter.Measure("à", 10));
        List<string> lines = PdfWriter.Wrap("Tubazione di scarico che attraversa la trave principale al piano primo", 100, 10);
        Assert.True(lines.Count > 1);
        Assert.All(lines, l => Assert.True(PdfWriter.Measure(l, 10) <= 100));
        Assert.Null(PdfWriter.JpegSize(new byte[] { 1, 2, 3 }));
        Assert.Equal((1200, 800, 3), PdfWriter.JpegSize(Jpeg(1200, 800)));
    }

    [Fact]
    public void The_view_is_coloured_by_severity_or_status_and_again_after_each_run()
    {
        var (service, source, approver) = Service();
        ElementInfo beam = Of(1, "OST_StructuralFraming"), pipe = Of(10, "OST_PipeCurves", 110), tray = Of(11, "OST_CableTray", 300);
        ElementInfo linked = Of(2, "OST_StructuralFraming");
        linked.Document = "Strutture.rvt";
        source.Next = new() { Raw(pipe, beam), Raw(tray, beam), Raw(tray, linked) };
        service.RunTest("pipes-beams", 10);
        service.RequestRuleApproval(service.ProposeRule(Rule(Severity.Critical, If("category", "eq", "OST_PipeCurves")), "assistant").Rule.Id);

        (ColorResult r, _, _) = service.ColorView("severity", null);
        Assert.Equal(3, r.Colored);           // the beam, the pipe and the tray
        Assert.Equal(1, r.Linked);            // the beam of the linked model cannot be coloured
        Assert.Equal(Palette.Of(Severity.Critical), source.Colored[new ElementRef("", 10)]);
        Assert.Equal(Palette.Of(Severity.Critical), source.Colored[new ElementRef("", 1)]); // the worst of its clashes

        // After a run the colours are put again: the pipe is no longer in a clash and goes back to normal.
        source.Next = new() { Raw(tray, beam), Raw(tray, linked) };
        int calls = source.ColorCalls;
        service.RunTest("pipes-beams", 10);
        Assert.Equal(calls + 1, source.ColorCalls);
        Assert.False(source.Colored.ContainsKey(new ElementRef("", 10)));

        (r, _, _) = service.ColorView("status", null);
        Assert.Equal(Palette.Of(ClashStatus.Active), source.Colored[new ElementRef("", 11)]);
        (r, _, _) = service.ColorView("none", null);
        Assert.Empty(source.Colored);
        Assert.True(r.Cleared > 0);
        calls = source.ColorCalls;
        service.RunTest("pipes-beams", 10);
        Assert.Equal(calls, source.ColorCalls); // nothing to colour any more
        Assert.Throws<ArgumentException>(() => service.ColorView("rainbow", null));
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void Names_of_saved_views_have_no_characters_the_modelling_program_refuses()
    {
        string name = Palette.ViewName("Tubazioni Tubo [12345] {a}; b: c|d");
        Assert.Equal("Clash-MCP - Tubazioni Tubo (12345) (a)- b- c-d", name);
        Assert.True(Palette.ViewName(new string('x', 300)).Length <= 120);
    }
}
