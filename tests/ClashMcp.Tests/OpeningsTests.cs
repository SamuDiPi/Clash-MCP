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
        Directory.Delete(source.Dir, true);
    }
}
