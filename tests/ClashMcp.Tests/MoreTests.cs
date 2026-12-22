using ClashMcp.Core;
using static ClashMcp.Tests.Make;

namespace ClashMcp.Tests;

public class MoreTests
{
    const string T = "pipes-beams";

    [Fact]
    public void A_running_search_can_be_stopped_and_leaves_the_register_as_it_was()
    {
        var (service, source, _) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(2, "Structural Framing")) };
        service.RunTest(T, 10);

        source.Next = new();
        source.DelayMs = 5000;
        Assert.True(service.RunTest(T, 0.05).Running);
        Assert.True(service.CancelRun());
        RunSummary stopped = service.RunStatus(10);
        Assert.True(stopped.Cancelled);
        Assert.False(service.CancelRun());

        // The interrupted run found nothing, but that must not resolve the clash.
        Assert.Equal(ClashStatus.New, service.Query(new ClashFilter()).Single().Status);
    }

    [Fact]
    public void A_partial_search_resolves_only_clashes_of_the_elements_it_checked()
    {
        var (service, source, _) = Service();
        ElementInfo pipe1 = El(1, "Pipes"), pipe2 = El(2, "Pipes");
        source.Next = new() { Raw(pipe1, El(10, "Structural Framing")), Raw(pipe2, El(11, "Structural Framing")) };
        service.RunTest(T, 10);

        // Pipe 1 was moved away; pipe 2 was not touched and is not checked again.
        source.Changed = new() { pipe1.Ref() };
        source.Next = new() { Raw(pipe2, El(11, "Structural Framing")) };
        RunSummary partial = service.RunTest(T, 10, onlyChanged: true);
        Assert.Equal((true, 0, 1), (partial.Partial, partial.Found, partial.Resolved));

        List<Clash> all = service.Query(new ClashFilter { IncludeResolved = true });
        Assert.Equal(ClashStatus.Resolved, all.Single(c => c.A.Id == 1).Status);
        Assert.NotEqual(ClashStatus.Resolved, all.Single(c => c.A.Id == 2).Status);

        // A deleted element is known by its id only.
        source.Changed = new() { pipe2.IdRef() };
        source.Next = new();
        Assert.Equal(1, service.RunTest(T, 10, onlyChanged: true).Resolved);

        // A source that cannot tell what changed checks everything, and says so.
        source.Changed = null;
        Assert.False(service.RunTest(T, 10, onlyChanged: true).Partial);
    }

    [Fact]
    public void Elements_that_overlap_by_construction_are_left_out_unless_the_test_asks_for_them()
    {
        var (service, source, _) = Service();
        source.Next = new()
        {
            Raw(El(1, "Pipes"), El(2, "Pipe Fittings"), relation: "connected"),
            Raw(El(3, "Fire Alarm Devices"), El(4, "Ceilings"), relation: "hosted"),
            Raw(El(5, "Pipes"), El(6, "Structural Framing")),
        };
        RunSummary run = service.RunTest(T, 10);
        Assert.Equal((1, 2), (run.Found, run.RelatedSkipped));

        service.SaveTest(new TestDefinition { Name = T, CategoriesA = { "Pipes" }, CategoriesB = { "Structural Framing" }, IncludeRelated = true });
        Assert.Equal(3, service.RunTest(T, 10).Found);
        Clash hosted = service.Query(new ClashFilter()).Single(c => c.Relation == "hosted");
        Assert.True(RuleEngine.Matches(Rule(Severity.Negligible, If("relation", "eq", "hosted")), hosted));
    }

    [Fact]
    public void A_clearance_test_needs_its_depth_and_other_kinds_are_refused()
    {
        var (service, _, _) = Service();
        var test = new TestDefinition { Name = "panels", CategoriesA = { "Electrical Equipment" }, CategoriesB = { "Pipes" }, Kind = "Clearance" };
        Assert.Throws<ArgumentException>(() => service.SaveTest(test));
        test.ClearanceMm = 800;
        Assert.Equal(("clearance", 800.0), (service.SaveTest(test).Kind, test.ClearanceMm!.Value));
        test.Kind = "soft";
        Assert.Throws<ArgumentException>(() => service.SaveTest(test));
        // The depth means nothing for a hard test and is not kept.
        Assert.Null(service.SaveTest(new TestDefinition { Name = "hard", CategoriesA = { "A" }, CategoriesB = { "B" }, ClearanceMm = 5 }).ClearanceMm);
    }

    [Fact]
    public void A_move_is_judged_before_it_is_made_and_made_only_if_the_user_agrees()
    {
        var (service, source, approver) = Service();
        ElementInfo pipe = El(1, "Pipes"), beam1 = El(10, "Structural Framing"), beam2 = El(11, "Structural Framing"), duct = El(20, "Ducts");
        source.Next = new() { Raw(pipe, beam1), Raw(pipe, beam2), Raw(El(2, "Pipes"), beam1) };
        service.RunTest(T, 10);
        string key1 = Clash.MakeKey(T, pipe, beam1), key2 = Clash.MakeKey(T, pipe, beam2);

        // After the move the pipe misses beam 1, still hits beam 2, and now hits a duct; a contact below tolerance does not count.
        source.AfterMove = new() { Raw(beam2, pipe), Raw(pipe, duct), Raw(pipe, El(30, "Walls"), volume: 0.1) };
        var one = new ElementRef("", 1);
        var move = new[] { one };
        MoveOutcome trial = service.TryMove(T, move, 150, 0, 0);
        Assert.Equal((key1, 1, 1), (trial.Resolved.Single(), trial.Remaining, trial.Created.Count));
        Assert.Equal(20, trial.Created[0].B.Id);
        Assert.Null(source.Moved);
        Assert.Equal(0, approver.Asked);
        Assert.Contains(service.Query(new ClashFilter()), c => c.Key == key1 && c.Status == ClashStatus.New);

        approver.Answer = Decision.Rejected;
        Assert.False(service.ApplyMove(T, move, 150, 0, 0).Applied);
        Assert.Null(source.Moved);

        approver.Answer = Decision.Approved;
        MoveOutcome applied = service.ApplyMove(T, move, 150, 0, 0);
        Assert.Equal((true, "Approved"), (applied.Applied, applied.UserDecision));
        Assert.Equal((one, 150.0, 0.0, 0.0), source.Moved!.Value);
        Assert.Single(approver.LastMove!.Created);
        Assert.Contains(service.Query(new ClashFilter()), c => c.Key == key2);

        Assert.Throws<ArgumentException>(() => service.TryMove(T, move, 0, 0, 0));
    }

    [Fact]
    public void Two_people_on_the_same_register_see_each_other_s_changes()
    {
        var (mine, source, approver) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(2, "Structural Framing")) };
        mine.RunTest(T, 10);
        var theirs = new ClashService(source, approver);
        string key = theirs.Query(new ClashFilter()).Single().Key;

        Thread.Sleep(30); // the file time must move
        theirs.UpdateClashes(new[] { key }, null, "seen by the other person", "MEP");
        Assert.Equal("seen by the other person", mine.GetClash(key).Note);

        Thread.Sleep(30);
        mine.UpdateClashes(new[] { key }, null, null, "STR");
        Clash c = theirs.GetClash(key);
        Assert.Equal(("seen by the other person", "STR"), (c.Note, c.Assignee));
    }

    [Fact]
    public void Rules_can_use_the_category_code_so_they_do_not_depend_on_the_language()
    {
        ElementInfo tubo = El(1, "Tubazioni"), pipe = El(1, "Pipes");
        tubo.CategoryCode = pipe.CategoryCode = "OST_PipeCurves";
        Rule rule = Rule(Severity.Minor, If("categoryCode", "eq", "OST_PipeCurves"));
        Assert.True(RuleEngine.Matches(rule, new Clash { A = tubo, B = El(2, "Muri") }));
        Assert.True(RuleEngine.Matches(rule, new Clash { A = pipe, B = El(2, "Walls") }));
        Assert.Empty(RuleEngine.Validate(rule));
    }

    [Fact]
    public void The_ifc_identifier_is_22_characters_of_the_ifc_alphabet()
    {
        Assert.Equal("0000000000000000000000", IfcGuid.FromGuid(Guid.Empty));
        Assert.Equal("3$$$$$$$$$$$$$$$$$$$$$", IfcGuid.FromGuid(new Guid("ffffffff-ffff-ffff-ffff-ffffffffffff")));
        // The first byte fills the first two characters: 0x01 is 0*64 + 1.
        Assert.StartsWith("01", IfcGuid.FromGuid(new Guid("01000000-0000-0000-0000-000000000000")));
        Assert.EndsWith("1", IfcGuid.FromGuid(new Guid("00000000-0000-0000-0000-000000000001")));
        string a = IfcGuid.FromGuid(new Guid("6f1e2a40-93b7-4d5c-8e21-0a7c5d3f9b12"));
        Assert.Equal(22, a.Length);
        Assert.NotEqual(a, IfcGuid.FromGuid(new Guid("6f1e2a40-93b7-4d5c-8e21-0a7c5d3f9b13")));
    }
}
