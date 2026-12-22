using ClashMcp.Core;
using Xunit;
using static ClashMcp.Tests.Make;

namespace ClashMcp.Tests;

public class BaseRulesTests
{
    static ElementInfo Of(long id, string code, string? system = null, params (string, string)[] parameters)
    {
        ElementInfo e = El(id, code, system, parameters: parameters);
        e.CategoryCode = code;
        return e;
    }

    [Fact]
    public void Every_base_rule_is_valid_and_has_its_own_code()
    {
        Assert.Equal(BaseRules.All.Count, BaseRules.All.Select(b => b.Code).Distinct().Count());
        foreach (BaseRule b in BaseRules.All) Assert.Empty(RuleEngine.Validate(b.ToRule()));
        foreach (BaseTest t in BaseRules.Tests) Assert.True(t.CategoriesA.Count > 0 && t.CategoriesB.Count > 0 && t.Name.Length > 0);
    }

    [Fact]
    public void Base_rules_clear_what_is_there_by_construction_and_rank_the_rest()
    {
        var (service, source, approver) = Service();
        ElementInfo lamp = Of(1, "OST_LightingFixtures"), ceiling = Of(2, "OST_Ceilings"), wall = Of(3, "OST_Walls"), beam = Of(4, "OST_StructuralFraming"),
                    tray = Of(5, "OST_CableTray"), pipe = Of(6, "OST_PipeCurves"), duct = Of(7, "OST_DuctCurves"),
                    chased = Of(8, "OST_Conduit", null, ("Posa", "Sottotraccia")), exposed = Of(9, "OST_Conduit", null, ("Posa", "A vista")),
                    drain = Of(10, "OST_PipeCurves", "Scarico acque nere"), socket = Of(11, "OST_ElectricalFixtures");
        source.Next = new()
        {
            Raw(lamp, ceiling), Raw(wall, socket), Raw(chased, wall), Raw(exposed, wall),
            Raw(tray, beam), Raw(tray, wall), Raw(pipe, tray), Raw(duct, pipe), Raw(drain, tray), Raw(tray, Of(12, "OST_Conduit")), Raw(Of(13, "OST_Conduit"), Of(14, "OST_Toposolid")),
        };
        service.RunTest("pipes-beams", 10);

        List<BaseRuleStatus> listed = service.ListBaseRules();
        Assert.All(listed, r => Assert.Null(r.State));
        Assert.Equal(1, listed.Single(r => r.Code == "B02").Matches);

        // Nothing changes until the person agrees; one question for all of them.
        approver.Answer = Decision.Rejected;
        Assert.False(service.ApplyBaseRules(Array.Empty<string>(), "assistant").Applied);
        Assert.Equal((1, BaseRules.All.Count), (approver.Asked, approver.LastRulesAsked));
        Assert.All(service.Query(new ClashFilter()), c => Assert.Equal(Severity.Unclassified, c.Severity));

        approver.Answer = Decision.Approved;
        BaseRulesOutcome done = service.ApplyBaseRules(Array.Empty<string>(), "assistant");
        Assert.True(done.Applied);
        Assert.Equal(2, approver.Asked);
        Assert.Equal(10, done.Reclassified);

        Severity Sev(ElementInfo a, ElementInfo b) => service.Query(new ClashFilter()).Single(c =>
            (c.A.Id == a.Id && c.B.Id == b.Id) || (c.A.Id == b.Id && c.B.Id == a.Id)).Severity;
        Assert.Equal(Severity.Negligible, Sev(lamp, ceiling));
        Assert.Equal(Severity.Negligible, Sev(socket, wall));     // whichever side the engine reported first
        Assert.Equal(Severity.Negligible, Sev(chased, wall));
        Assert.Equal(Severity.Unclassified, Sev(exposed, wall));  // a conduit in view through a wall is left to a person
        Assert.Equal(Severity.Negligible, Sev(Of(13, "OST_Conduit"), Of(14, "OST_Toposolid"))); // a buried conduit is in the ground by construction
        Assert.Equal(Severity.Critical, Sev(tray, beam));
        Assert.Equal(Severity.Major, Sev(tray, wall));
        Assert.Equal(Severity.Major, Sev(pipe, tray));
        Assert.Equal(Severity.Major, Sev(duct, pipe));
        Assert.Equal(Severity.Major, Sev(drain, tray));
        Assert.Equal(Severity.Minor, Sev(tray, Of(12, "OST_Conduit")));

        // Asking again changes nothing and asks nobody.
        BaseRulesOutcome again = service.ApplyBaseRules(new[] { "b02", "B20" }, "assistant");
        Assert.Equal((2, 0, 2), (again.AlreadyApproved.Count, again.Asked.Count, approver.Asked));
        Assert.Equal("Approved", service.ListBaseRules().Single(r => r.Code == "B20").State);
        Assert.Throws<ArgumentException>(() => service.ApplyBaseRules(new[] { "B99" }, "assistant"));
    }
}
