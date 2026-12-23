using ClashMcp.Core;
using Xunit;

namespace ClashMcp.Tests;

public class BuriedTests
{
    static BuriedRun Run(long id, string network, double x0, double y0, double z0, double x1, double y1, double z1, double radius = 50, double? cover = null, string? code = "OST_Conduit") => new()
    {
        Element = new ElementInfo { Id = id, Category = "Conduits", CategoryCode = code, Name = "tubo" },
        Network = network, X0 = x0, Y0 = y0, Z0 = z0, X1 = x1, Y1 = y1, Z1 = z1, HalfWidthMm = radius, HalfHeightMm = radius, CoverMm = cover,
    };

    static List<BuriedFinding> Check(BuriedSettings settings, params BuriedRun[] runs) =>
        BuriedEngine.Check(new BuriedModel { Runs = runs.ToList() }, settings, new List<string>());

    [Fact]
    public void Two_networks_too_close_are_told_apart_as_crossing_or_parallel()
    {
        var settings = new BuriedSettings { Categories = { "Conduits" }, Distances = { new NetworkDistance { A = "Elettrico", B = "Gas", CrossingMm = 300, ParallelMm = 500 } } };
        BuriedRun power = Run(1, "Elettrico", 0, 0, -800, 10000, 0, -800);
        // Crosses 250 mm above, axis to axis: 150 mm free between two pieces of radius 50.
        BuriedRun gasAcross = Run(2, "gas", 5000, -3000, -550, 5000, 3000, -550);
        // Runs beside for 6 m, 500 mm axis to axis: 400 mm free.
        BuriedRun gasBeside = Run(3, "Gas", 2000, 500, -800, 8000, 500, -800);
        // Another network with no rule: never reported.
        BuriedRun water = Run(4, "Acqua", 0, 120, -800, 10000, 120, -800);

        List<BuriedFinding> found = Check(settings, power, gasAcross, gasBeside, water);
        BuriedFinding crossing = Assert.Single(found, f => f.Kind == "crossing" && f.Elements.Any(e => e.Id == 1));
        Assert.Equal((150, 300), (crossing.Measured, crossing.Required));
        Assert.Equal(new long[] { 1, 2 }, crossing.Elements.Select(e => e.Id));
        BuriedFinding parallel = Assert.Single(found, f => f.Kind == "parallel");
        Assert.Equal((400, 500, 6), (parallel.Measured, parallel.Required, parallel.LengthM));
        Assert.DoesNotContain(found, f => f.Elements.Any(e => e.Id == 4));

        // Far enough: nothing.
        gasBeside.Y0 = gasBeside.Y1 = 700;
        gasAcross.Z0 = gasAcross.Z1 = -300;
        Assert.DoesNotContain(Check(settings, power, gasBeside), f => f.Kind == "parallel");
        Assert.Empty(Check(settings, power, gasAcross));

        // "*" stands for any network, and a rule that names both wins over it.
        settings.Distances.Add(new NetworkDistance { CrossingMm = 100, ParallelMm = 100 });
        Assert.Contains(Check(settings, power, water), f => f.Kind == "parallel" && f.Required == 100);
        gasAcross.Z0 = gasAcross.Z1 = -550;
        Assert.Contains(Check(settings, power, gasAcross), f => f.Kind == "crossing" && f.Required == 300);
    }

    [Fact]
    public void Pieces_of_one_line_are_not_measured_against_each_other()
    {
        var settings = new BuriedSettings { Categories = { "Conduits" }, Distances = { new NetworkDistance { CrossingMm = 300, ParallelMm = 300 } } };
        BuriedRun one = Run(1, "Elettrico", 0, 0, 0, 5000, 0, 0), two = Run(2, "Elettrico", 5200, 200, 0, 5200, 5000, 0);
        one.NextAtEnd = two.Ref;
        two.NextAtStart = one.Ref;
        BuriedRun branch = Run(3, "Elettrico", 2500, 150, 0, 2500, 4000, 0); // leaves from the side of the first
        Assert.DoesNotContain(Check(settings, one, two, branch), f => f.Elements.Any(e => e.Id == 1));
    }

    [Fact]
    public void Depth_and_slope_are_checked_only_where_a_limit_is_given()
    {
        var settings = new BuriedSettings
        {
            Categories = { "Pipes" },
            MinCoverMm = { new NetworkLimit { Value = 600 }, new NetworkLimit { Network = "Gas", Value = 900 } },
            MinSlopePercent = { new NetworkLimit { Network = "Fognatura", Value = 1 } },
        };
        var skipped = new List<string>();
        List<BuriedFinding> found = BuriedEngine.Check(new BuriedModel
        {
            Runs =
            {
                Run(1, "Elettrico", 0, 0, 0, 1000, 0, 0, cover: 650),
                Run(2, "Elettrico", 0, 0, 0, 1000, 0, 0, cover: 400),
                Run(3, "Gas", 0, 0, 0, 1000, 0, 0, cover: 650),
                Run(4, "Elettrico", 0, 0, 0, 1000, 0, 0),                 // no ground above: not judged
                Run(5, "Fognatura", 0, 5000, 0, 10000, 5000, -50, cover: 2000), // 0.5 %
                Run(6, "Fognatura", 0, 9000, 0, 10000, 9000, -150, cover: 2000), // 1.5 %
                Run(7, "Elettrico", 0, 12000, 0, 10000, 12000, 0, cover: 2000), // flat, but not by gravity
            },
        }, settings, skipped);
        Assert.Equal(new long[] { 2, 3 }, found.Where(f => f.Kind == "cover").Select(f => f.Elements[0].Id).OrderBy(i => i));
        BuriedFinding slope = Assert.Single(found, f => f.Kind == "slope");
        Assert.Equal((5, 0.5, "%"), (slope.Elements[0].Id, slope.Measured, slope.Unit));
        // What has no limit is skipped and said, never guessed.
        Assert.Equal(2, skipped.Count);
        Assert.Contains(skipped, s => s.StartsWith("distances"));
        Assert.Contains(skipped, s => s.StartsWith("stretches"));
    }

    [Fact]
    public void A_stretch_of_conduit_is_measured_between_chambers()
    {
        var settings = new BuriedSettings { Categories = { "Conduits" }, MaxPullLengthM = 30, MaxBends = 1 };
        // Chamber, 20 m, bend, 15 m, bend, 5 m, chamber, then 10 m more beyond it.
        BuriedRun a = Run(1, "E", 0, 0, 0, 20000, 0, 0), b = Run(2, "E", 20200, 200, 0, 20200, 15200, 0),
                  c = Run(3, "E", 20400, 15400, 0, 25400, 15400, 0), d = Run(4, "E", 25800, 15400, 0, 35800, 15400, 0);
        void Join(BuriedRun one, BuriedRun two) { one.NextAtEnd = two.Ref; two.NextAtStart = one.Ref; }
        Join(a, b); Join(b, c); Join(c, d);
        var model = new BuriedModel
        {
            Runs = { a, b, c, d, Run(9, "Acqua", 0, 9000, 0, 90000, 9000, 0, code: "OST_PipeCurves") },
            Chambers = { new BuriedChamber { MinX = 25300, MaxX = 25900, MinY = 15100, MaxY = 15700, MinZ = -500, MaxZ = 500 } },
        };
        List<BuriedFinding> found = BuriedEngine.Check(model, settings, new List<string>());
        BuriedFinding pull = Assert.Single(found, f => f.Kind == "pull");
        Assert.Equal(3, pull.Elements.Count);                 // stops at the chamber
        Assert.InRange(pull.Measured, 40, 41);                // 20 + 15 + 5 and the two fittings
        BuriedFinding bends = Assert.Single(found, f => f.Kind == "bends");
        Assert.Equal((2, 1), (bends.Measured, bends.Required));
        // A long pipe is not a conduit to pull cables through.
        Assert.DoesNotContain(found, f => f.Elements.Any(e => e.Id == 9));

        // Without the chamber the whole line is one stretch.
        model.Chambers.Clear();
        Assert.Equal(4, Assert.Single(BuriedEngine.Check(model, settings, new List<string>()), f => f.Kind == "pull").Elements.Count);
    }

    [Fact]
    public void The_limits_are_saved_only_when_the_person_agrees_and_new_findings_are_told()
    {
        var source = new FakeSource();
        var approver = new FakeApprover();
        var service = new ClashService(source, approver);
        Assert.Null(service.GetBuriedSettings());
        Assert.Throws<InvalidOperationException>(() => service.CheckBuried());
        Assert.Throws<ArgumentException>(() => service.SetBuriedSettings(new BuriedSettings()));

        var settings = new BuriedSettings { Categories = { "Conduits" }, MinCoverMm = { new NetworkLimit { Value = 600 } } };
        approver.Answer = Decision.Rejected;
        Assert.False(service.SetBuriedSettings(settings).Saved);
        Assert.Null(service.GetBuriedSettings());
        approver.Answer = Decision.Approved;
        Assert.True(service.SetBuriedSettings(settings).Saved);
        Assert.Equal("tester", service.GetBuriedSettings()!.ApprovedBy);

        source.Buried = new BuriedModel { Runs = { Run(1, "E", 0, 0, 0, 1000, 0, 0, cover: 300), Run(2, "E", 0, 5000, 0, 1000, 5000, 0) } };
        BuriedReport first = service.CheckBuried();
        Assert.Equal((2, 1, 1), (first.Runs, first.Total, first.New));
        Assert.Equal(1, first.ByKind["cover"]);
        Assert.Equal(3, first.Skipped.Count);
        Assert.Contains(first.Warnings, w => w.StartsWith("1 pieces have no ground"));

        source.Buried.Runs[0].CoverMm = 700;
        source.Buried.Runs[1].CoverMm = 100;
        BuriedReport second = service.CheckBuried();
        Assert.Equal((1, 1, 1), (second.Total, second.New, second.Gone));
        Assert.True(second.Findings[0].New);

        // The findings are in the register like any clash: a state, a rule, a note, a picture, an export.
        List<Clash> filed = service.Query(new ClashFilter { Test = ClashService.BuriedTest });
        Clash open = Assert.Single(filed);
        Assert.Single(service.Query(new ClashFilter { Test = ClashService.BuriedTest, Statuses = new() { ClashStatus.Resolved } })); // the one of the first check, closed by itself
        Assert.Equal(second.Findings[0].Key, open.Key);
        Assert.Equal(("cover", 100, 600), (open.Finding!.Kind, open.Finding.Measured, open.Finding.Required));
        Assert.Equal(2, open.A.Id);
        Assert.True(service.Show(new[] { open.Key }, null, true).Elements > 0);

        (Rule rule, _) = service.ProposeRule(new Rule
        {
            Name = "Tubo poco profondo", Reason = "La profondità di posa è sotto il minimo del progetto.", Severity = Severity.Major,
            Conditions = { new Condition { Field = "finding", Op = "eq", Value = "cover" } },
        }, "assistant");
        service.RequestRuleApproval(rule.Id);
        Assert.Equal(Severity.Major, service.Query(new ClashFilter { Test = ClashService.BuriedTest }).Single(c => c.Key == open.Key).Severity);
        Assert.Equal("Major", service.CheckBuried().Findings[0].Severity);

        // Two measures on one element are two entries; the test is run only by its own check and its name is kept.
        service.SetBuriedSettings(new BuriedSettings { Categories = { "Conduits" }, MinCoverMm = { new NetworkLimit { Value = 600 } }, MinSlopePercent = { new NetworkLimit { Value = 1 } } });
        Assert.Equal(2, service.CheckBuried().Findings.Count(x => x.Elements[0].Id == 2));
        Assert.Throws<InvalidOperationException>(() => service.RunTest(ClashService.BuriedTest, 1));
        Assert.Throws<ArgumentException>(() => service.SaveTest(new TestDefinition { Name = "Interrati", CategoriesA = { "a" }, CategoriesB = { "b" } }));
        Directory.Delete(source.Dir, true);
    }
}
