using System.IO.Compression;
using System.Xml.Linq;
using ClashMcp.Core;
using static ClashMcp.Tests.Make;

namespace ClashMcp.Tests;

public class RegisterTests
{
    const string T = "pipes-beams";

    [Fact]
    public void A_clash_keeps_its_identity_and_state_from_one_run_to_the_next()
    {
        var (service, source, _) = Service();
        ElementInfo pipe = El(1, "Pipes"), beam = El(2, "Structural Framing"), beam2 = El(3, "Structural Framing");
        source.Next = new() { Raw(pipe, beam), Raw(pipe, beam2) };

        RunSummary first = service.RunTest(T, 10);
        Assert.Equal((2, 2, 0), (first.Found, first.New, first.Resolved));
        Clash c = service.Query(new ClashFilter()).First(x => x.B.Id == 2 || x.A.Id == 2);
        Assert.Equal(ClashStatus.New, c.Status);
        service.UpdateClashes(new[] { c.Key }, null, "ask the plumber", "MEP");

        // Same pair reported with the two elements swapped: still the same clash.
        source.Next = new() { Raw(beam, pipe) };
        RunSummary second = service.RunTest(T, 10);
        Assert.Equal((1, 0, 1), (second.Found, second.New, second.Resolved));
        Clash again = service.GetClash(c.Key);
        Assert.Equal(ClashStatus.Active, again.Status);
        Assert.Equal("ask the plumber", again.Note);
        Assert.Equal("MEP", again.Assignee);

        // The resolved one comes back: reopened, not new.
        source.Next = new() { Raw(pipe, beam), Raw(pipe, beam2) };
        RunSummary third = service.RunTest(T, 10);
        Assert.Equal((0, 1), (third.New, third.Reopened));
        Assert.DoesNotContain(service.Query(new ClashFilter()), x => x.Status == ClashStatus.Resolved);
    }

    [Fact]
    public void Tolerance_drops_small_overlaps_but_never_an_unverified_one()
    {
        var (service, source, _) = Service();
        source.Next = new()
        {
            Raw(El(1, "Pipes"), El(2, "Structural Framing"), volume: 0.2),
            Raw(El(3, "Pipes"), El(4, "Structural Framing"), volume: 0, verified: false),
            Raw(El(5, "Pipes"), El(6, "Structural Framing"), volume: 50),
        };
        RunSummary run = service.RunTest(T, 10);
        Assert.Equal((2, 1, 1), (run.Found, run.BelowTolerance, run.Unverified));
    }

    [Fact]
    public void One_pipe_through_many_beams_is_one_group()
    {
        var (service, source, _) = Service();
        ElementInfo pipe = El(1, "Pipes");
        source.Next = Enumerable.Range(10, 5).Select(i => Raw(El(i, "Structural Framing"), pipe)).ToList();
        source.Next.Add(Raw(El(2, "Pipes"), El(30, "Structural Framing")));
        RunSummary run = service.RunTest(T, 10);
        Assert.Equal(2, run.Groups);

        List<GroupSummary> groups = service.Groups(new ClashFilter(), "element");
        Assert.Equal(5, groups.Single(g => g.Key == "1").Count);
        Assert.Contains("[1]", groups.Single(g => g.Key == "1").Label);
        Assert.Equal(5, service.Query(new ClashFilter { Group = "1" }).Count);
    }

    [Fact]
    public void A_proposed_rule_changes_nothing_until_the_user_approves_it()
    {
        var (service, source, approver) = Service();
        source.Next = new()
        {
            Raw(El(1, "Pipes", size: 20), El(2, "Walls", parameters: ("Fire Rating", ""))),
            Raw(El(3, "Pipes", size: 20), El(4, "Walls", parameters: ("Fire Rating", "REI 120"))),
            Raw(El(5, "Pipes", size: 110), El(6, "Walls")),
        };
        service.RunTest(T, 10);

        Rule rule = Rule(Severity.Negligible,
            If("category", "eq", "Pipes", "a"), If("sizeMm", "lt", "25", "a"),
            If("category", "eq", "Walls", "b"), If("param:Fire Rating", "missing", null, "b"));
        (Rule saved, RulePreview preview) = service.ProposeRule(rule, "assistant");
        Assert.Equal((RuleState.Proposed, 1, 1), (saved.State, preview.Matches, preview.WouldChange));
        Assert.All(service.Query(new ClashFilter()), c => Assert.Equal(Severity.Unclassified, c.Severity));

        approver.Answer = Decision.Later;
        Assert.Equal(Decision.Later, service.RequestRuleApproval(saved.Id).Decision);
        Assert.Equal(RuleState.Proposed, service.ListRules().Single().State);

        approver.Answer = Decision.Approved;
        service.RequestRuleApproval(saved.Id);
        Rule approved = service.ListRules().Single();
        Assert.Equal((RuleState.Approved, "tester", "assistant"), (approved.State, approved.DecidedBy, approved.ProposedBy));
        Clash hit = service.Query(new ClashFilter { Severities = new() { Severity.Negligible } }).Single();
        Assert.Equal((1L, saved.Id), (hit.A.Id, hit.RuleId));
        Assert.Equal(2, service.Query(new ClashFilter { Severities = new() { Severity.Unclassified } }).Count);

        // The rule is applied by the engine to clashes found later, with nobody asked again.
        int asked = approver.Asked;
        source.Next.Add(Raw(El(8, "Walls"), El(7, "Pipes", size: 16)));
        service.RunTest(T, 10);
        Assert.Equal(2, service.Query(new ClashFilter { Rule = saved.Id }).Count);
        Assert.Equal(asked, approver.Asked);

        Assert.Throws<InvalidOperationException>(() => service.WithdrawRule(saved.Id));
    }

    [Fact]
    public void A_rejected_rule_is_kept_as_rejected_and_not_applied()
    {
        var (service, source, approver) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(2, "Structural Framing")) };
        service.RunTest(T, 10);
        Rule saved = service.ProposeRule(Rule(Severity.Negligible, If("category", "eq", "Pipes")), "assistant").Rule;
        approver.Answer = Decision.Rejected;
        service.RequestRuleApproval(saved.Id);
        Assert.Equal(RuleState.Rejected, service.ListRules().Single().State);
        Assert.Equal(Severity.Unclassified, service.Query(new ClashFilter()).Single().Severity);
        service.WithdrawRule(saved.Id);
        Assert.Empty(service.ListRules());
    }

    [Fact]
    public void When_rules_overlap_the_most_severe_wins()
    {
        var (service, source, _) = Service();
        source.Next = new() { Raw(El(1, "Ducts"), El(2, "Structural Framing")), Raw(El(3, "Ducts"), El(4, "Walls")) };
        service.RunTest(T, 10);

        Rule broad = service.ProposeRule(Rule(Severity.Negligible, If("category", "eq", "Ducts")), "assistant").Rule;
        service.RequestRuleApproval(broad.Id);
        Rule narrow = Rule(Severity.Critical, If("category", "eq", "Ducts", "a"), If("category", "eq", "Structural Framing", "b"));
        (Rule critical, RulePreview preview) = service.ProposeRule(narrow, "assistant");
        Assert.Equal((1, 1, 0), (preview.Matches, preview.WouldChange, preview.Overridden));
        service.RequestRuleApproval(critical.Id);

        List<Clash> all = service.Query(new ClashFilter());
        Assert.Equal(Severity.Critical, all[0].Severity);
        Assert.Equal(Severity.Negligible, all[1].Severity);

        // A later, broader "minor" rule cannot pull the critical one down.
        RulePreview late = service.ProposeRule(Rule(Severity.Minor, If("category", "eq", "Structural Framing")), "assistant").Preview;
        Assert.Equal((1, 0, 1), (late.Matches, late.WouldChange, late.Overridden));
    }

    [Fact]
    public void Conditions_with_missing_data_do_not_match_and_bad_rules_are_refused()
    {
        var clash = new Clash { A = El(1, "Pipes"), B = El(2, "Walls"), VolumeCm3 = 5 };
        Assert.False(RuleEngine.Matches(Rule(Severity.Minor, If("sizeMm", "lt", "25")), clash));
        Assert.False(RuleEngine.Matches(Rule(Severity.Minor, If("system", "neq", "Waste")), clash));
        Assert.True(RuleEngine.Matches(Rule(Severity.Minor, If("system", "missing")), clash));
        Assert.True(RuleEngine.Matches(Rule(Severity.Minor, If("volumeCm3", "lte", "5,0")), clash));
        Assert.True(RuleEngine.Matches(Rule(Severity.Minor, If("category", "in", "Ducts; walls")), clash));
        // a and b must be two different elements: one pipe cannot play both sides.
        Assert.False(RuleEngine.Matches(Rule(Severity.Minor, If("category", "eq", "Pipes", "a"), If("category", "eq", "Pipes", "b")), clash));

        var (service, _, _) = Service();
        Assert.Throws<ArgumentException>(() => service.ProposeRule(new Rule { Name = "x", Severity = Severity.Minor, Conditions = { If("category", "eq", "Pipes") } }, "a"));
        Assert.Throws<ArgumentException>(() => service.ProposeRule(Rule(Severity.Minor, If("colour", "eq", "red")), "a"));
        Assert.Throws<ArgumentException>(() => service.ProposeRule(Rule(Severity.Minor, If("sizeMm", "lt", "small")), "a"));
        Assert.Throws<ArgumentException>(() => service.ProposeRule(Rule(Severity.Unclassified, If("category", "eq", "Pipes")), "a"));
    }

    [Fact]
    public void Accepting_a_clash_needs_the_user_and_survives_the_next_run()
    {
        var (service, source, approver) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(2, "Structural Framing")) };
        service.RunTest(T, 10);
        string key = service.Query(new ClashFilter()).Single().Key;

        approver.Answer = Decision.Rejected;
        Assert.Equal(0, service.UpdateClashes(new[] { key }, ClashStatus.Approved, "sleeve foreseen", null).Changed);
        Assert.Equal(ClashStatus.New, service.GetClash(key).Status);

        approver.Answer = Decision.Approved;
        service.UpdateClashes(new[] { key }, ClashStatus.Approved, "sleeve foreseen", null);
        service.RunTest(T, 10);
        Clash c = service.GetClash(key);
        Assert.Equal((ClashStatus.Approved, "tester", "sleeve foreseen"), (c.Status, c.ApprovedBy, c.Note));

        Assert.Throws<ArgumentException>(() => service.UpdateClashes(new[] { key }, ClashStatus.Resolved, null, null));
    }

    [Fact]
    public void The_register_is_read_back_from_its_file()
    {
        var (service, source, approver) = Service();
        source.Next = new() { Raw(El(1, "Pipes", "Domestic Cold Water", 32), El(2, "Structural Framing")) };
        service.RunTest(T, 10);
        Rule rule = service.ProposeRule(Rule(Severity.Major, If("system", "contains", "cold")), "assistant").Rule;
        service.RequestRuleApproval(rule.Id);

        var reopened = new ClashService(source, approver);
        Clash c = reopened.Query(new ClashFilter()).Single();
        Assert.Equal((Severity.Major, rule.Id, 32.0), (c.Severity, c.RuleId, c.A.SizeMm));
        Assert.Single(reopened.ListTests());
        Assert.False(File.Exists(source.StorePath + ".tmp"));
    }

    [Fact]
    public void A_slow_search_reports_progress_and_blocks_other_calls_until_it_ends()
    {
        var (service, source, _) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(2, "Structural Framing")) };
        source.DelayMs = 600;
        RunSummary started = service.RunTest(T, 0.05);
        Assert.True(started.Running);
        Assert.Throws<InvalidOperationException>(() => service.ListTests());
        RunSummary done = service.RunStatus(10);
        Assert.Equal((false, 1), (done.Running, done.Found));
        Assert.Single(service.Query(new ClashFilter()));
    }

    [Fact]
    public void A_failed_search_is_reported_and_leaves_the_register_alone()
    {
        var (service, source, _) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(2, "Structural Framing")) };
        service.RunTest(T, 10);
        source.Fail = new InvalidOperationException("geometry engine gave up");
        var error = Assert.Throws<InvalidOperationException>(() => service.RunTest(T, 10));
        Assert.Contains("geometry engine gave up", error.Message);
        source.Fail = null;
        Assert.Equal(ClashStatus.New, service.Query(new ClashFilter()).Single().Status);
    }

    [Fact]
    public void Exports_stay_in_the_export_folder_whatever_name_is_asked()
    {
        var (service, source, _) = Service();
        ElementInfo pipe = El(1, "Pipes");
        pipe.IfcGuid = "0abcdefghijklmnopqrstu";
        source.Next = new()
        {
            Raw(pipe, El(2, "Structural Framing")), Raw(pipe, El(3, "Structural Framing")),
            Raw(El(4, "Pipes"), El(5, "Structural Framing", parameters: ("Comments", "=cmd"))),
        };
        service.RunTest(T, 10);
        service.UpdateClashes(new[] { service.Query(new ClashFilter { Group = "4" }).Single().Key }, null, "=HYPERLINK(\"x\")", null);

        string exportDir = Path.Combine(source.Dir, "clash-export");
        (string bcf, int topics) = service.ExportBcf(@"..\..\evil\report.exe", new ClashFilter(), perGroup: true);
        Assert.Equal((Path.Combine(exportDir, "report.bcf"), 2), (bcf, topics));

        using (ZipArchive zip = ZipFile.OpenRead(bcf))
        {
            Assert.NotNull(zip.GetEntry("bcf.version"));
            ZipArchiveEntry markup = zip.Entries.First(e => e.Name == "markup.bcf" && Read(e).Descendants("Title").Single().Value.Contains("2 clashes"));
            XDocument view = Read(zip.GetEntry(markup.FullName.Replace("markup.bcf", "viewpoint.bcfv"))!);
            Assert.Equal(3, view.Descendants("Component").Count());
            Assert.Contains(view.Descendants("Component"), c => (string?)c.Attribute("IfcGuid") == pipe.IfcGuid);
        }
        Assert.Equal(3, service.ExportBcf("each", new ClashFilter(), perGroup: false).Topics);

        (string csv, int rows) = service.ExportCsv("C:/Windows/table", new ClashFilter());
        Assert.Equal((Path.Combine(exportDir, "table.csv"), 3), (csv, rows));
        string text = File.ReadAllText(csv);
        Assert.Equal(4, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", text);

        static XDocument Read(ZipArchiveEntry entry)
        {
            using Stream s = entry.Open();
            return XDocument.Load(s);
        }
    }

    [Fact]
    public void Showing_a_group_sends_each_element_once()
    {
        var (service, source, _) = Service();
        ElementInfo pipe = El(1, "Pipes");
        source.Next = new() { Raw(pipe, El(2, "Structural Framing")), Raw(pipe, El(3, "Structural Framing", document: "STR.rvt")) };
        service.RunTest(T, 10);
        Assert.Equal(3, service.Show(null, "1", true));
        Assert.Contains(new ElementRef("STR.rvt", 3), source.Shown);
        Assert.Throws<ArgumentException>(() => service.Show(null, null, true));
    }

    [Fact]
    public void Without_a_model_every_call_says_so()
    {
        var (service, source, _) = Service();
        source.Open = false;
        Assert.Contains("No model", Assert.Throws<InvalidOperationException>(() => service.ListTests()).Message);
    }
}
