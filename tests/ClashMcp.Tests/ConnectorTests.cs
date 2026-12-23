using System.IO.Compression;
using System.Text.Json;
using ClashMcp.Core;
using ClashMcp.Server;
using static ClashMcp.Tests.Make;

namespace ClashMcp.Tests;

/// <summary>What the connector offers beyond plain tool calls: ready-made requests, pictures, history, hints, progress.</summary>
public class ConnectorTests
{
    static JsonElement Send(McpServer server, object message, Action<string>? notify = null) =>
        JsonDocument.Parse(server.Handle(JsonSerializer.Serialize(message), notify)!).RootElement;

    static McpServer Offline() => new((tool, args, progress) => new ToolAnswer("{}"));

    /// <summary>A server joined to a register through a real pipe.</summary>
    static (McpServer Server, CancellationTokenSource Stop, Task Host) Joined(ClashService service)
    {
        string pipeName = "clash-mcp-test-" + Guid.NewGuid().ToString("N");
        var stop = new CancellationTokenSource();
        Task host = Pipe.Host(pipeName, service, stop.Token);
        return (new McpServer((tool, args, progress) => Pipe.Call(pipeName, tool, args, progress)), stop, host);
    }

    static List<RawClash> Pipes(params long[] ids) =>
        ids.Select(id => Raw(El(id, "Pipes"), El(100 + id, "Structural Framing"))).ToList();

    // ---- ready-made requests -------------------------------------------

    [Fact]
    public void The_ready_made_requests_are_listed_and_filled()
    {
        McpServer server = Offline();
        JsonElement init = Send(server, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } });
        Assert.True(init.GetProperty("result").GetProperty("capabilities").TryGetProperty("prompts", out _));

        JsonElement list = Send(server, new { jsonrpc = "2.0", id = 2, method = "prompts/list" }).GetProperty("result").GetProperty("prompts");
        Assert.Equal(Prompts.All.Count, list.GetArrayLength());
        Assert.All(list.EnumerateArray(), p =>
        {
            Assert.NotEqual("", p.GetProperty("title").GetString());
            Assert.NotEqual("", p.GetProperty("description").GetString());
        });

        string Text(string name, object arguments) =>
            Send(server, new { jsonrpc = "2.0", id = 3, method = "prompts/get", @params = new { name, arguments } })
                .GetProperty("result").GetProperty("messages")[0].GetProperty("content").GetProperty("text").GetString()!;

        Assert.Contains("da 2026-12-14.", Text("riunione-di-coordinamento", new { dal = "2026-12-14" }));
        Assert.Contains("da l'ultima sessione di lavoro.", Text("riunione-di-coordinamento", new { }));
        Assert.Contains("interferenze 4711.", Text("risolvi-un-gruppo", new { gruppo = "4711" }));

        JsonElement missing = Send(server, new { jsonrpc = "2.0", id = 4, method = "prompts/get", @params = new { name = "risolvi-un-gruppo" } });
        Assert.Equal(-32602, missing.GetProperty("error").GetProperty("code").GetInt32());
        JsonElement unknown = Send(server, new { jsonrpc = "2.0", id = 5, method = "prompts/get", @params = new { name = "nothing" } });
        Assert.Equal(-32602, unknown.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public void No_request_leaves_a_placeholder_or_tells_the_assistant_to_decide_alone()
    {
        foreach (PromptDef prompt in Prompts.All)
        {
            var values = prompt.Arguments.Where(a => a.Required).ToDictionary(a => a.Name, a => "x");
            string text = prompt.Fill(values);
            Assert.DoesNotContain("${", text);
            Assert.Contains("Non approvare e non accettare niente da solo", text);
        }
    }

    // ---- guidance ------------------------------------------------------

    [Fact]
    public void The_register_says_what_is_worth_doing_now()
    {
        var source = new FakeSource();
        var service = new ClashService(source, new FakeApprover());
        var day0 = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        DateTime now = day0;
        service.Clock = () => now;

        // An empty register has one thing to do, and it is the first check.
        Assert.Equal("Primo controllo di un modello", Assert.Single(service.NextSteps()).Command);

        service.SaveTest(new TestDefinition { Name = "pipes-beams", CategoriesA = { "Pipes" }, CategoriesB = { "Structural Framing" } });
        Assert.Contains("mai stato lanciato", Assert.Single(service.NextSteps()).Why);

        source.Next = new()
        {
            Raw(El(1, "Pipes"), El(101, "Structural Framing")),
            Raw(El(2, "Fire Alarm Devices", part: "param:Mostra copertura"), El(102, "Structural Framing")),
        };
        service.RunTest("pipes-beams", 10);
        List<string> commands = service.NextSteps().Select(s => s.Command).ToList();
        Assert.Equal(new[] { "Togli le interferenze non reali", "Classifica le interferenze" }, commands);

        (Rule rule, _) = service.ProposeRule(Rule(Severity.Critical, If("category", "eq", "Pipes", "a")), "assistant");
        Assert.Contains(service.NextSteps(), s => s.Why.StartsWith("Una proposta aspetta"));
        service.RequestRuleApproval(rule.Id);
        Assert.Contains(service.NextSteps(), s => s.Command == "Prepara la riunione di coordinamento");

        now = day0.AddDays(9);
        NextStep first = service.NextSteps()[0];
        Assert.Equal("Controllo settimanale", first.Command);
        Assert.Contains("9 giorni", first.Why);

        // Every command named in a step is one of the ready-made requests, and every step has a sentence to say.
        Assert.All(service.NextSteps(), s =>
        {
            Assert.NotEqual("", s.Say);
            Assert.True(s.Command.Length == 0 || Prompts.All.Any(p => p.Title == s.Command), s.Command);
        });
    }

    [Fact]
    public void Elements_take_another_type_only_after_a_trial_and_the_yes_of_the_person_at_the_model()
    {
        var (service, source, approver) = Service();
        ElementInfo chamber = El(1, "Pipes"), other = El(2, "Pipes"), beam = El(10, "Structural Framing"), wall = El(20, "Walls");
        source.Next = new() { Raw(chamber, beam) };
        service.RunTest("pipes-beams", 10);
        source.Types = new() { new TypeInfo { Id = 500, Family = "Pozzetto", Name = "40x40", Count = 3 }, new TypeInfo { Id = 501, Family = "Pozzetto", Name = "60x60" }, new TypeInfo { Id = 502, Family = "Scatola", Name = "S1" } };
        Assert.Equal(2, service.ListTypes("Generic Models", "pozzett").Count);
        Assert.Throws<ArgumentException>(() => service.ListTypes(" "));

        source.Swap = new ReplacePlan
        {
            Elements = { 1, 2 }, Category = "Pipes", FromTypes = { ["Pozzetto : 40x40"] = 2 }, ToType = source.Types[1], Touched = { 1, 2 }, Tried = true,
            // The bigger chamber no longer touches the beam but touches the wall; the two changed ones touching each other do not count.
            Clashes = { Raw(chamber, wall), Raw(chamber, other) }, Lost = { "Codice → 2" }, Disconnected = { 2 },
        };
        var request = new ReplaceRequest { SameTypeAs = 1, Level = "Interrato", TypeId = 501 };
        ReplaceOutcome tried = service.TryReplace(request, "pipes-beams");
        Assert.Equal(2, tried.Count);
        Assert.Single(tried.Resolved);
        Assert.Equal(20, Assert.Single(tried.Created).B.Id);
        Assert.Equal(new[] { "Codice → 2" }, tried.Lost);
        Assert.Equal(new long[] { 2 }, tried.Disconnected);
        Assert.Null(source.Swapped);

        Assert.Throws<ArgumentException>(() => service.TryReplace(new ReplaceRequest { TypeId = 501 }));
        Assert.Throws<ArgumentException>(() => service.TryReplace(new ReplaceRequest { Ids = { 1 } }));
        Assert.Throws<ArgumentException>(() => service.TryReplace(new ReplaceRequest { Ids = { 1 }, SameTypeAs = 1, TypeId = 501 }));
        Assert.Throws<ArgumentException>(() => service.TryReplace(new ReplaceRequest { Ids = { 1 }, WidthMm = -5 }));
        Assert.Throws<ArgumentException>(() => service.TryReplace(new ReplaceRequest { Ids = { 1 }, WidthMm = 300, DiameterMm = 50 }));
        Assert.Throws<KeyNotFoundException>(() => service.TryReplace(request, "nessuno"));

        approver.Answer = Decision.Rejected;
        Assert.False(service.ApplyReplace(request).Applied);
        Assert.Null(source.Swapped);
        approver.Answer = Decision.Approved;
        ReplaceOutcome done = service.ApplyReplace(request);
        Assert.True(done.Applied);
        Assert.Equal(501, source.Swapped!.TypeId);
        Assert.Equal(2, approver.LastSwap!.Count);

        source.Edit = new EditStatus { Shared = true, Held = { new HeldElement(1, "anna") } };
        int asked = approver.Asked;
        Assert.Throws<InvalidOperationException>(() => service.ApplyReplace(request));
        Assert.Equal(asked, approver.Asked);
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void A_jump_asked_by_direction_tries_every_side_and_keeps_the_one_that_touches_least()
    {
        var (service, source, approver) = Service();
        ElementInfo tray = El(1, "Pipes"), beam = El(10, "Structural Framing"), beam2 = El(11, "Structural Framing"), wall = El(20, "Walls"), duct = El(30, "Pipes");
        source.Next = new() { Raw(tray, beam) };
        service.RunTest("pipes-beams", 10);
        ElementInfo top = El(-2, "Pipes");
        BypassPlan Plan(double rise, params RawClash[] clashes) => new() { Kind = "cableTray", RiseMm = rise, Touched = { 1 }, Temporary = { -1, -2, -3 }, Clashes = clashes.ToList() };
        source.JumpToward = new()
        {
            ["over"] = Plan(350, Raw(top, wall)),            // clears both beams, touches a wall
            ["under"] = Plan(300, Raw(top, beam2)),          // lower, but still on the second beam
            ["left"] = Plan(250),                            // touches nothing at all
            ["right"] = null,                                // does not fit
        };
        var obstacle = new ElementRef("", 10);
        var more = new[] { new ElementRef("", 11) };

        Assert.Throws<ArgumentException>(() => service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 0, direction: "over"));            // no clearance
        Assert.Throws<ArgumentException>(() => service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 300, direction: "over", clearanceMm: 100));
        Assert.Throws<ArgumentException>(() => service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 0, direction: "diagonal", clearanceMm: 100));

        BypassOutcome under = service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 0, moreObstacles: more, direction: "under", clearanceMm: 100);
        Assert.False(under.ObstacleCleared);                      // the second beam counts as an obstacle too
        Assert.Equal(("under", 100d), (under.Direction, under.ClearanceMm!.Value));

        BypassOutcome best = service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 0, moreObstacles: more, direction: "auto", clearanceMm: 100);
        Assert.Equal("left", best.Direction);
        Assert.Empty(best.Hits);
        Assert.Equal(new[] { "left", "over", "under", "right" }, best.Alternatives!.Select(a => a.Direction));
        Assert.NotNull(best.Alternatives!.Single(a => a.Direction == "right").Error);

        approver.Answer = Decision.Approved;
        Assert.True(service.ApplyBypass("pipes-beams", 1, obstacle, 0, 0, 0, moreObstacles: more, direction: "auto", clearanceMm: 100).Applied);
        Assert.Equal(("left", 100d, 11L), (source.Jumped!.Direction, source.Jumped.ClearanceMm!.Value, source.Jumped.MoreObstacles.Single().Id));

        source.JumpToward = new() { ["over"] = null, ["under"] = null, ["left"] = null, ["right"] = null };
        Assert.Throws<InvalidOperationException>(() => service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 0, direction: "auto", clearanceMm: 100));
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void One_value_goes_on_many_elements_only_after_the_yes_and_the_studio_names_are_used()
    {
        var (service, source, approver) = Service();
        source.Param = new ParameterPlan { ToChange = { 1, 2 }, Already = { 3 }, Missing = { 4 }, Kind = "String", Before = { "1: a vista" } };
        var request = new SetParameterRequest { Ids = { 1, 2, 3, 4 }, Name = " Posa ", Value = "interrata" };
        ParameterOutcome tried = service.TrySetParameter(request);
        Assert.Equal(("Posa", 2), (tried.Name, tried.Plan.ToChange.Count));
        Assert.Null(source.ParamWritten);
        Assert.Throws<ArgumentException>(() => service.TrySetParameter(new SetParameterRequest { Name = "Posa", Value = "x" }));
        Assert.Throws<ArgumentException>(() => service.TrySetParameter(new SetParameterRequest { Ids = { 1 }, Name = " ", Value = "x" }));

        approver.Answer = Decision.Rejected;
        Assert.False(service.ApplySetParameter(request).Applied);
        approver.Answer = Decision.Approved;
        Assert.True(service.ApplySetParameter(request).Applied);
        Assert.Equal("interrata", source.ParamWritten!.Value);
        source.Param = new ParameterPlan { Already = { 1 } };
        Assert.Throws<InvalidOperationException>(() => service.ApplySetParameter(request));

        // The names of the studio: the base rules on laying and the parameters a jump copies follow them.
        Assert.Equal(("Impianto", "Posa"), (service.GetParameterNames().System, service.GetParameterNames().Laying));
        Assert.Throws<ArgumentException>(() => service.SetParameterNames(new StudioNames { System = " ", Laying = "Posa" }));
        approver.Answer = Decision.Rejected;
        Assert.False(service.SetParameterNames(new StudioNames { System = "Sistema", Laying = "Tipo posa" }).Saved);
        approver.Answer = Decision.Approved;
        Assert.True(service.SetParameterNames(new StudioNames { System = " Sistema ", Laying = "Tipo posa", TrayParameters = new() { "Coperchio", "Impianto elettrico" } }).Saved);
        Assert.Equal("Sistema", service.GetParameterNames().System);
        Assert.Contains(service.ListBaseRules().Single(b => b.Code == "B05").Conditions, c => c.Field == "param:Posa"); // the ready-made text stays
        service.ApplyBaseRules(new[] { "B05" }, "assistant");
        Assert.Contains(service.ListRules().Single(r => r.Name.StartsWith("[B05]")).Conditions, c => c.Field == "param:Tipo posa");
        StudioNames names = service.GetParameterNames();
        Assert.Equal(new[] { "Workset", "Coperchio", "Impianto elettrico" }, KeptParameters.Names("cableTray", names));
        Assert.Equal("Impianto elettrico", KeptParameters.Find("cableTray", "IMPIANTO ELETTRICO", names));
        Assert.Null(KeptParameters.Find("cableTray", "Impianto", names));                  // the whole name must match
        Assert.Equal("Impianto", KeptParameters.Find("cableTray", "Impianto"));             // without a list, the usual words

        // Saved for the next start of the program on this computer.
        var again = new ClashService(source, approver, Path.Combine(source.Dir, "nomi-parametri.json"));
        Assert.Equal("Tipo posa", again.GetParameterNames().Laying);
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void A_problem_report_has_what_the_colleague_needs_to_understand_it()
    {
        var (service, source, approver) = Service();
        (string path, string text) = service.ReportProblem("scavallo della passerella", "un tratto dritto tra le curve", "le curve sono staccate", new long[] { 123, 456, 123 }, "apply_bypass id 123 obstacle 456 dzMm 120");
        Assert.True(File.Exists(path));
        Assert.Contains("Versione: ", text);
        Assert.Contains("ID coinvolti: 123, 456", text);
        Assert.Contains("le curve sono staccate", text);
        Assert.Contains("apply_bypass id 123", text);
        Assert.Equal(text, File.ReadAllText(path));
        Assert.Throws<ArgumentException>(() => service.ReportProblem(" ", null, null, Array.Empty<long>(), null));
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void Asked_what_it_can_do_it_answers_without_a_model_and_names_only_real_requests()
    {
        Assert.NotEmpty(Capabilities.All);
        Assert.NotEmpty(Capabilities.Limits);
        Assert.All(Capabilities.All, c =>
        {
            Assert.NotEqual("", c.Say);
            Assert.True(c.Command.Length == 0 || Prompts.All.Any(p => p.Title == c.Command), c.Command);
        });
        // Every ready-made request is among the things it says it can do, apart from the answer itself.
        Assert.All(Prompts.All.Where(p => p.Name != "cosa-sai-fare"), p => Assert.Contains(Capabilities.All, c => c.Command == p.Title));
        Assert.Contains(Tools.All, t => t.Name == "what_can_you_do");
    }

    // ---- hints ---------------------------------------------------------

    [Fact]
    public void Every_tool_says_whether_it_reads_writes_or_destroys()
    {
        JsonElement tools = Send(Offline(), new { jsonrpc = "2.0", id = 1, method = "tools/list" }).GetProperty("result").GetProperty("tools");
        var byName = tools.EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
        Assert.All(byName.Values, t =>
        {
            Assert.NotEqual("", t.GetProperty("title").GetString());
            JsonElement hints = t.GetProperty("annotations");
            Assert.False(hints.GetProperty("readOnlyHint").GetBoolean() && hints.GetProperty("destructiveHint").GetBoolean());
            Assert.False(hints.GetProperty("openWorldHint").GetBoolean());
        });

        bool Reads(string name) => byName[name].GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean();
        bool Destroys(string name) => byName[name].GetProperty("annotations").GetProperty("destructiveHint").GetBoolean();
        Assert.True(Reads("list_clashes"));
        Assert.True(Reads("changes_since"));
        Assert.True(Reads("try_move"));
        // Whatever asks the person for a decision, or changes the model, is never passed off as reading.
        foreach (string name in new[] { "apply_move", "request_rule_approval", "request_exclusion_approval", "update_clashes", "propose_rule", "propose_exclusion", "run_test", "delete_test", "export_bcf" })
            Assert.False(Reads(name), name);
        Assert.True(Destroys("apply_move"));
        Assert.True(Destroys("delete_test"));
        Assert.False(Destroys("run_test"));
    }

    // ---- progress ------------------------------------------------------

    [Fact]
    public void Progress_goes_only_to_a_client_that_asked_for_it()
    {
        var server = new McpServer((tool, args, progress) =>
        {
            progress?.Invoke(1, 4);
            progress?.Invoke(3, 4);
            return new ToolAnswer("{}");
        });
        var sent = new List<string>();
        Send(server, new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "run_status", arguments = new { } } }, sent.Add);
        Assert.Empty(sent);

        Send(server, new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = "run_status", arguments = new { }, _meta = new { progressToken = "t-9" } } }, sent.Add);
        Assert.Equal(2, sent.Count);
        JsonElement last = JsonDocument.Parse(sent[1]).RootElement;
        Assert.Equal("notifications/progress", last.GetProperty("method").GetString());
        Assert.False(last.TryGetProperty("id", out _));
        Assert.Equal("t-9", last.GetProperty("params").GetProperty("progressToken").GetString());
        Assert.Equal(3, last.GetProperty("params").GetProperty("progress").GetInt32());
        Assert.Equal(4, last.GetProperty("params").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_running_test_tells_how_far_it_is_through_the_pipe()
    {
        var (service, source, _) = Service();
        source.Next = Pipes(1, 2, 3);
        source.DelayMs = 1500;
        var (server, stop, host) = Joined(service);

        var sent = new List<string>();
        JsonElement answer = Send(server, new
        {
            jsonrpc = "2.0", id = 1, method = "tools/call",
            @params = new { name = "run_test", arguments = new { name = "pipes-beams" }, _meta = new { progressToken = 5 } },
        }, sent.Add);

        Assert.NotEmpty(sent);
        JsonElement first = JsonDocument.Parse(sent[0]).RootElement.GetProperty("params");
        Assert.Equal(5, first.GetProperty("progressToken").GetInt32());
        Assert.Equal(3, first.GetProperty("total").GetInt32());
        JsonElement result = JsonDocument.Parse(answer.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        Assert.Equal(3, result.GetProperty("found").GetInt32());

        stop.Cancel();
        await host;
    }

    // ---- pictures ------------------------------------------------------

    [Fact]
    public async Task Showing_a_clash_can_bring_back_a_picture()
    {
        var (service, source, _) = Service();
        source.Next = Pipes(1);
        service.RunTest("pipes-beams", 10);
        string key = service.Query(new ClashFilter())[0].Key;
        var (server, stop, host) = Joined(service);

        JsonElement Show(object arguments) =>
            Send(server, new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "show_clash", arguments } })
                .GetProperty("result").GetProperty("content");

        // The view cannot give a picture: the answer says so and carries text only.
        JsonElement none = Show(new { keys = new[] { key }, image = true });
        Assert.Equal(1, none.GetArrayLength());
        Assert.Contains("not available", none[0].GetProperty("text").GetString());

        source.Picture = new byte[] { 1, 2, 3, 250 };
        JsonElement plain = Show(new { keys = new[] { key } });
        Assert.Equal(1, plain.GetArrayLength());
        Assert.Equal(ImageKind.None, source.LastImage);

        JsonElement pictured = Show(new { keys = new[] { key }, image = true });
        Assert.Equal(2, pictured.GetArrayLength());
        Assert.Equal("image", pictured[1].GetProperty("type").GetString());
        Assert.Equal("image/jpeg", pictured[1].GetProperty("mimeType").GetString());
        Assert.Equal(source.Picture, Convert.FromBase64String(pictured[1].GetProperty("data").GetString()!));
        Assert.Equal(2, JsonDocument.Parse(pictured[0].GetProperty("text").GetString()!).RootElement.GetProperty("elementsShown").GetInt32());

        source.Picture = new byte[800_000];
        JsonElement huge = Show(new { keys = new[] { key }, image = true });
        Assert.Equal(1, huge.GetArrayLength());
        Assert.Contains("too large", huge[0].GetProperty("text").GetString());

        stop.Cancel();
        await host;
    }

    [Fact]
    public void A_BCF_file_can_carry_a_picture_for_each_issue()
    {
        var (service, source, _) = Service();
        source.Next = Pipes(1, 2);
        service.RunTest("pipes-beams", 10);
        source.Picture = new byte[] { 9, 8, 7 };

        (string path, int topics, int snapshots) = service.ExportBcf("with-pictures", new ClashFilter(), perGroup: false, snapshots: true);
        Assert.Equal(2, topics);
        Assert.Equal(2, snapshots);
        Assert.Equal(ImageKind.Png, source.LastImage);
        using (ZipArchive zip = ZipFile.OpenRead(path))
        {
            List<ZipArchiveEntry> pictures = zip.Entries.Where(e => e.FullName.EndsWith("/snapshot.png")).ToList();
            Assert.Equal(2, pictures.Count);
            using var copy = new MemoryStream();
            using (Stream s = pictures[0].Open()) s.CopyTo(copy);
            Assert.Equal(source.Picture, copy.ToArray());
            ZipArchiveEntry markup = zip.Entries.First(e => e.FullName.EndsWith("/markup.bcf"));
            using var reader = new StreamReader(markup.Open());
            Assert.Contains("<Snapshot>snapshot.png</Snapshot>", reader.ReadToEnd());
        }

        // Without asking, the view of the model is not touched and the file has no pictures.
        int shows = source.Shows;
        (string plain, _, int none) = service.ExportBcf("plain", new ClashFilter(), perGroup: false);
        Assert.Equal(0, none);
        Assert.Equal(shows, source.Shows);
        using (ZipArchive zip = ZipFile.OpenRead(plain))
            Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("snapshot.png"));

        source.Next = Pipes(Enumerable.Range(1, ClashService.MaxSnapshots + 1).Select(i => (long)i).ToArray());
        service.RunTest("pipes-beams", 10);
        Assert.Throws<ArgumentException>(() => service.ExportBcf("too-many", new ClashFilter(), perGroup: false, snapshots: true));
    }

    // ---- history -------------------------------------------------------

    [Fact]
    public void The_register_tells_what_changed_from_a_date_on()
    {
        var (service, source, approver) = Service();
        var day0 = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        DateTime now = day0;
        service.Clock = () => now;

        source.Next = Pipes(1, 2, 3);
        service.RunTest("pipes-beams", 10);

        now = day0.AddDays(7);
        source.Next = Pipes(2, 3, 4);
        service.RunTest("pipes-beams", 10);

        ChangeReport week = service.ChangesSince(day0.AddDays(6), null);
        Assert.Equal(1, week.New);
        Assert.Equal(1, week.Resolved);
        Assert.Equal(0, week.Reopened);
        Assert.Equal(3, week.OpenThen);
        Assert.Equal(3, week.OpenNow);
        Assert.Equal(1, week.Runs);
        CategoryChange row = Assert.Single(week.ByCategories);
        Assert.Equal("Pipes / Structural Framing", row.Categories);
        Assert.Equal((1, 1, 3), (row.New, row.Resolved, row.OpenNow));
        Assert.Single(week.NewKeys);

        now = day0.AddDays(8);
        source.Next = Pipes(1, 2, 3, 4);
        service.RunTest("pipes-beams", 10);
        string accepted = service.Query(new ClashFilter()).First(c => c.A.Id == 2).Key;
        service.UpdateClashes(new[] { accepted }, ClashStatus.Approved, null, null);

        ChangeReport later = service.ChangesSince(day0.AddDays(7.5), null);
        Assert.Equal((0, 0, 1, 1), (later.New, later.Resolved, later.Reopened, later.Accepted));
        Assert.Equal(3, later.OpenThen);
        Assert.Equal(3, later.OpenNow); // four found, one accepted

        // From the beginning everything is new, and nothing was open before.
        ChangeReport all = service.ChangesSince(day0.AddDays(-1), null);
        Assert.Equal(4, all.New);
        Assert.Equal(0, all.OpenThen);
        Assert.Equal(0, service.ChangesSince(day0.AddDays(-1), "another test").New);

        List<RunRecord> runs = service.ListRuns(null, 2);
        Assert.Equal(2, runs.Count);
        Assert.Equal(now, runs[0].At);
        Assert.Equal(4, runs[0].Open);
        Assert.Equal(1, runs[0].Reopened);
    }

    [Fact]
    public async Task What_changed_is_asked_with_a_plain_date()
    {
        var (service, source, _) = Service();
        source.Next = Pipes(1, 2);
        service.RunTest("pipes-beams", 10);
        var (server, stop, host) = Joined(service);

        JsonElement Call(object arguments) =>
            Send(server, new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "changes_since", arguments } }).GetProperty("result");

        JsonElement report = JsonDocument.Parse(Call(new { since = "2020-01-31" }).GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
        Assert.Equal(2, report.GetProperty("new").GetInt32());
        Assert.Equal(2, JsonDocument.Parse(Call(new { }).GetProperty("content")[0].GetProperty("text").GetString()!).RootElement.GetProperty("new").GetInt32());
        Assert.True(Call(new { since = "last Monday" }).GetProperty("isError").GetBoolean());

        stop.Cancel();
        await host;
    }

    // ---- history and undo ----------------------------------------------

    [Fact]
    public void Every_change_goes_in_the_history_and_the_last_one_can_be_undone_step_by_step()
    {
        var (service, source, approver) = Service();
        ElementInfo tray = El(1, "Pipes"), beam = El(10, "Structural Framing");
        source.Next = new() { Raw(tray, beam) };
        service.RunTest("pipes-beams", 10);
        Assert.Equal("There is no change made through the register to undo.", service.TryUndo().Refused);

        // Three changes: a move, a jump, a parameter.
        Assert.True(service.ApplyMove("pipes-beams", new[] { new ElementRef("", 1) }, 0, 0, 200).Applied);
        source.Jump = new BypassPlan { Kind = "cableTray", LengthMm = 3000, RiseMm = 300, Touched = { 1 } };
        Assert.True(service.ApplyBypass("pipes-beams", 1, new ElementRef("", 10), 0, 0, 300).Applied);
        source.Param = new ParameterPlan { ToChange = { 1, 2 }, Kind = "String" };
        ParameterOutcome written = service.ApplySetParameter(new SetParameterRequest { Ids = { 1, 2 }, Name = "Posa", Value = "a vista" });
        Assert.Equal(3, written.Record);

        List<ChangeRecord> history = service.ListHistory();
        Assert.Equal(new[] { "parameter", "bypass", "move" }, history.Select(h => h.Kind));
        Assert.All(history, h => Assert.Equal("tester", h.By));
        Assert.Contains("z 200 mm", history[2].Summary);
        Assert.Equal(new long[] { 901, 902, 903, 904, 911, 912, 913, 914 }, history[1].Created);
        Assert.Single(service.ListHistory(kind: "bypass"));
        Assert.Equal(3, service.ListHistory(element: 1).Count);
        Assert.Single(service.ListHistory(element: 912));

        // The jump cannot go back while the parameter written after it holds the same element; the last one asks the yes in Revit.
        int asked = approver.Asked;
        Assert.Contains("Changes 3", service.TryUndo(2).Refused);
        UndoOutcome tried = service.TryUndo();
        Assert.Equal((3, (string?)null), (tried.Change!.Number, tried.Refused));
        Assert.Empty(source.Undone);
        approver.Answer = Decision.Later;
        Assert.False(service.ApplyUndo().Applied);
        Assert.Empty(source.Undone);
        Assert.False(service.ListHistory()[0].Undone);
        approver.Answer = Decision.Approved;
        UndoOutcome undone = service.ApplyUndo(3);
        Assert.True(undone.Applied);
        Assert.Equal(asked + 2, approver.Asked);
        Assert.Equal("parameter", source.Undone.Single().Kind);
        Assert.Equal("prima", source.Undone[0].Values![0].Text);

        // The undo is in the history, and the next one goes back to the jump.
        history = service.ListHistory();
        Assert.Equal(("undo", 3), (history[0].Kind, history[0].UndoOf!.Value));
        Assert.True(history.Single(h => h.Number == 3).Undone);
        Assert.Equal(2, service.TryUndo().Change!.Number);

        // An element of the jump was deleted by hand: refused, and nothing is asked.
        source.Gone.Add(912);
        asked = approver.Asked;
        UndoOutcome refused = service.ApplyUndo();
        Assert.False(refused.Applied);
        Assert.Contains("912", refused.Refused);
        Assert.Equal(asked, approver.Asked);
        source.Gone.Clear();

        Assert.True(service.ApplyUndo().Applied);
        Assert.Equal(new long[] { 901, 902, 903, 904, 911, 912, 913, 914 }, service.ListHistory()[0].Deleted);
        Assert.True(service.ApplyUndo().Applied);    // the move
        Assert.Equal(-200, source.Undone[^1].DzMm);
        Assert.NotNull(service.TryUndo().Refused);   // nothing left

        // The history is kept with the register.
        Assert.Contains("\"history\"", File.ReadAllText(source.StorePath));
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void An_older_change_can_be_undone_when_nothing_after_it_touched_the_same_elements()
    {
        var (service, source, approver) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(10, "Structural Framing")) };
        service.RunTest("pipes-beams", 10);
        var pipe = new[] { new ElementRef("", 1) };

        service.ApplyMove("pipes-beams", pipe, 0, 0, 100);                                                   // 1: element 1
        source.Param = new ParameterPlan { ToChange = { 5, 6 }, Kind = "String" };
        service.ApplySetParameter(new SetParameterRequest { Ids = { 5, 6 }, Name = "Posa", Value = "a vista" }); // 2: elements 5 and 6
        service.ApplyMove("pipes-beams", pipe, 0, 0, 50);                                                    // 3: element 1 again

        // The parameter touched other elements: it can go back, though it is not the last change.
        Assert.Null(service.TryUndo(2).Refused);
        Assert.True(service.ApplyUndo(2).Applied);
        Assert.Equal("parameter", source.Undone.Single().Kind);
        Assert.Contains("already undone", service.TryUndo(2).Refused);

        // The first move cannot, while the third holds the same element.
        UndoOutcome blocked = service.TryUndo(1);
        Assert.Contains("Changes 3", blocked.Refused);
        Assert.Contains("1", blocked.Refused);
        Assert.Single(source.Undone);

        // Once the third is undone, the first can go.
        Assert.True(service.ApplyUndo().Applied);
        Assert.Equal(-50, source.Undone[^1].DzMm);
        Assert.True(service.ApplyUndo(1).Applied);
        Assert.Equal(-100, source.Undone[^1].DzMm);

        Assert.Contains("no change number 99", service.TryUndo(99).Refused);
        Assert.Contains("itself an undo", service.TryUndo(service.ListHistory()[0].Number).Refused);
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void Views_of_solved_groups_are_listed_and_deleted_only_after_the_yes()
    {
        var (service, source, approver) = Service();
        source.Next = new() { Raw(El(1, "Pipes"), El(10, "Structural Framing")) };
        service.RunTest("pipes-beams", 10);
        service.RequestRuleApproval(service.ProposeRule(Rule(Severity.Major, If("category", "eq", "Pipes")), "assistant").Rule.Id);
        string live = service.SaveGroupViews(null, 15).Single().View.Name;
        source.Views["Clash-MCP - Tubazioni vecchie (77)"] = new();
        source.Views["Clash-MCP"] = new();
        source.Views["Pianta piano terra"] = new();

        // The view of a group still open stays; the register view and the others are never considered.
        Assert.Equal(new[] { "Clash-MCP - Tubazioni vecchie (77)" }, service.OldViews());

        // Solved: its view becomes old too.
        source.Next = new();
        service.RunTest("pipes-beams", 10);
        Assert.Contains(live, service.OldViews());
        Assert.Equal(2, service.OldViews().Count);

        Assert.Throws<ArgumentException>(() => service.DeleteOldViews(new[] { "Pianta piano terra" }));
        approver.Answer = Decision.Rejected;
        Assert.Empty(service.DeleteOldViews(null).Deleted);
        Assert.Equal(4, source.Views.Count);
        approver.Answer = Decision.Approved;
        (List<string> asked, _, List<string> deleted) = service.DeleteOldViews(new[] { live });
        Assert.Equal(new[] { live }, deleted);
        Assert.Single(asked);
        Assert.Equal("views", service.ListHistory()[0].Kind);
        Assert.Null(service.ListHistory()[0].Undo);
        Assert.Equal(new[] { "Clash-MCP - Tubazioni vecchie (77)" }, service.OldViews());
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void With_two_revit_open_the_user_chooses_which_one_answers()
    {
        string dir = Path.Combine(Path.GetTempPath(), "clash-mcp-tests", Guid.NewGuid().ToString("N"));
        string before = Sessions.Dir;
        Func<int, bool> alive = Sessions.Alive;
        try
        {
            Sessions.Dir = dir;
            Sessions.Alive = pid => pid != 666;
            var sent = new List<string>();
            var router = new SessionRouter((pipe, tool, args, progress) => { sent.Add(pipe); return new ToolAnswer("{}"); });
            JsonElement none = default;
            JsonElement Which(string w) => System.Text.Json.JsonDocument.Parse("{\"which\":\"" + w + "\"}").RootElement;

            Assert.Throws<PipeException>(() => router.Call("model_info", none, null));
            Assert.Contains("No Revit", router.Call("list_sessions", none, null).Json);

            Sessions.Write(new SessionInfo { Pid = 100, Pipe = Sessions.PipeOf(100), Revit = "2025", Model = "Ospedale_MEP", Started = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc) });
            router.Call("model_info", none, null);
            Assert.Equal("clash-mcp-100", sent.Single());

            // A second Revit: nothing goes until the user says which.
            Sessions.Write(new SessionInfo { Pid = 200, Pipe = Sessions.PipeOf(200), Revit = "2026", Model = "Scuola_ELE", Started = new DateTime(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc) });
            PipeException two = Assert.Throws<PipeException>(() => router.Call("model_info", none, null));
            Assert.Contains("1) Ospedale_MEP", two.Message);
            Assert.Contains("2) Scuola_ELE", two.Message);
            Assert.Contains("choose_session", two.Message);
            Assert.Single(sent);

            Assert.Contains("Scuola_ELE", router.Call("choose_session", Which("scuola"), null).Json);
            router.Call("model_info", none, null);
            Assert.Equal("clash-mcp-200", sent[^1]);
            router.Call("choose_session", Which("1"), null);
            router.Call("model_info", none, null);
            Assert.Equal("clash-mcp-100", sent[^1]);
            Assert.Throws<ArgumentException>(() => router.Call("choose_session", Which("caserma"), null));

            // A Revit that stopped without closing leaves its file: it is cleared and not offered.
            Sessions.Write(new SessionInfo { Pid = 666, Pipe = Sessions.PipeOf(666), Model = "Vecchio" });
            Assert.Equal(2, Sessions.List().Count);
            Assert.False(File.Exists(Path.Combine(dir, "666.json")));

            // The chosen one closes: with one left, requests go to it.
            Sessions.Remove(100);
            router.Call("model_info", none, null);
            Assert.Equal("clash-mcp-200", sent[^1]);
        }
        finally
        {
            Sessions.Dir = before;
            Sessions.Alive = alive;
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void How_to_undo_is_never_sent_to_the_assistant()
    {
        var result = new BypassResult { Segments = { 1 }, Undo = new UndoData { Kind = "bypass", Piece = 7 } };
        string json = System.Text.Json.JsonSerializer.Serialize(result, Json.Options);
        Assert.DoesNotContain("Piece", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("undo", json, StringComparison.OrdinalIgnoreCase);
    }

    // ---- workshared models ---------------------------------------------

    [Fact]
    public void In_a_workshared_model_a_move_respects_who_holds_the_element()
    {
        var (service, source, approver) = Service();
        ElementInfo pipe = El(1, "Pipes"), beam = El(2, "Structural Framing");
        pipe.Workset = "Meccanico";
        beam.Workset = "Strutture";
        source.Next = new() { Raw(pipe, beam) };
        service.RunTest("pipes-beams", 10);
        var move = new[] { new ElementRef("", 1) };

        // A model that is not workshared says nothing about worksets.
        Assert.Null(service.TryMove("pipes-beams", move, 100, 0, 0).Edit);

        // Held by someone else: the trial still answers and says who, the real move is refused before asking anybody.
        source.Edit = new EditStatus { Shared = true, Worksets = { "Meccanico" }, Held = { new HeldElement(1, "maria") } };
        MoveOutcome trial = service.TryMove("pipes-beams", move, 100, 0, 0);
        Assert.Equal(("Meccanico", "maria"), (trial.Edit!.Worksets.Single(), trial.Edit.Held.Single().By));
        Assert.Single(trial.Resolved);
        InvalidOperationException held = Assert.Throws<InvalidOperationException>(() => service.ApplyMove("pipes-beams", move, 100, 0, 0));
        Assert.Contains("element 1 by maria", held.Message);
        Assert.Equal(0, approver.Asked);
        Assert.Null(source.Moved);

        // Central is ahead: synchronise first.
        source.Edit = new EditStatus { Shared = true, Worksets = { "Meccanico" }, OutOfDate = { 1 } };
        Assert.Contains("synchronise", Assert.Throws<InvalidOperationException>(() => service.ApplyMove("pipes-beams", move, 100, 0, 0)).Message);
        Assert.Equal(0, approver.Asked);

        // Free: the person is asked, knowing the element will be borrowed, and then it moves.
        source.Edit = new EditStatus { Shared = true, Worksets = { "Meccanico" } };
        MoveOutcome applied = service.ApplyMove("pipes-beams", move, 100, 0, 0);
        Assert.True(applied.Applied);
        Assert.Equal(1, approver.Asked);
        Assert.Equal("Meccanico", approver.LastMove!.Edit!.Worksets.Single());
        Assert.NotNull(source.Moved);
    }

    [Fact]
    public async Task Several_elements_move_together_with_what_belongs_to_them()
    {
        var (service, source, approver) = Service();
        ElementInfo tray = El(1, "Pipes"), elbow = El(2, "Pipes"), box = El(3, "Pipes");
        ElementInfo beam = El(10, "Structural Framing"), wall = El(20, "Walls");
        source.Next = new() { Raw(tray, beam), Raw(elbow, beam), Raw(box, beam), Raw(El(9, "Pipes"), beam) };
        service.RunTest("pipes-beams", 10);
        source.Runs[1] = new long[] { 2 };       // joined to the tray
        source.HostedOn[1] = new long[] { 3 };   // a box fixed on the tray
        source.Strained = new() { 77 };          // a device that stays, with a moved conduit joined to it
        // Moved together they all miss the beam; the box now touches a wall.
        source.AfterMove = new() { Raw(box, wall) };
        var one = new[] { new ElementRef("", 1) };

        // Alone, only the clash of that one element is judged, and nothing is said about a set.
        MoveOutcome alone = service.TryMove("pipes-beams", one, 0, 0, 200);
        Assert.Equal(new long[] { 1 }, alone.Moved);
        Assert.Null(alone.Set);
        Assert.Single(alone.Resolved);

        // By ids: the clashes of every moved element are judged, those of other elements are left alone.
        MoveOutcome both = service.TryMove("pipes-beams", new[] { new ElementRef("", 1), new ElementRef("", 2), new ElementRef("", 1) }, 0, 0, 200);
        Assert.Equal(new long[] { 1, 2 }, both.Moved);
        Assert.Equal(2, both.Resolved.Count);

        // Up to the next junction: what is joined, not what is fixed on it.
        MoveOutcome run = service.TryMove("pipes-beams", one, 0, 0, 200, "run");
        Assert.Equal(new long[] { 1, 2 }, run.Moved);

        // With everything that belongs to it: the answer says why each element moves and where the move pulls.
        MoveOutcome whole = service.TryMove("pipes-beams", one, 0, 0, 200, "Connected");
        Assert.Equal("connected", source.LastFollow);
        Assert.Equal(new long[] { 1, 2, 3 }, whole.Moved);
        Assert.Equal((1, 1, 1), (whole.Set!.Named.Count, whole.Set.Connected.Count, whole.Set.Hosted.Count));
        Assert.Equal(77, Assert.Single(whole.Set.Strained));
        Assert.Equal(3, whole.Resolved.Count);
        Assert.Equal(20, Assert.Single(whole.Created).B.Id);
        Assert.Equal(3, source.LastTried.Count);
        Assert.Throws<ArgumentException>(() => service.TryMove("pipes-beams", one, 0, 0, 200, "everything"));

        // Through the tools, as the assistant asks it, and applied as one change after one question.
        string pipeName = "clash-mcp-test-" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        Task host = Pipe.Host(pipeName, service, stop.Token);
        JsonElement Args(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;
        JsonElement tried = JsonDocument.Parse(Pipe.Call(pipeName, "try_move", Args(new { test = "pipes-beams", ids = new[] { 1, 2 }, dzMm = 200 })).Json).RootElement;
        Assert.Equal(2, tried.GetProperty("moved").GetArrayLength());
        JsonElement applied = JsonDocument.Parse(Pipe.Call(pipeName, "apply_move", Args(new { test = "pipes-beams", id = 1, follow = "connected", dzMm = 200 })).Json).RootElement;
        Assert.True(applied.GetProperty("applied").GetBoolean());
        Assert.Equal(1, applied.GetProperty("set").GetProperty("hosted").GetArrayLength());
        Assert.Equal(1, approver.Asked);
        Assert.Equal(3, approver.LastMove!.Set!.All().Count);
        Assert.Equal(new long[] { 1, 2, 3 }, source.MovedAll.Select(m => m.Id));
        Assert.Throws<PipeException>(() => Pipe.Call(pipeName, "try_move", Args(new { test = "pipes-beams", dzMm = 200 })));
        stop.Cancel();
        await host;

        // Too much to be a fix: refused.
        source.Runs[1] = Enumerable.Range(100, ClashService.MaxMoved + 1).Select(i => (long)i).ToArray();
        Assert.Throws<ArgumentException>(() => service.TryMove("pipes-beams", one, 0, 0, 200, "connected"));
    }

    [Fact]
    public void A_tray_jumps_over_an_obstacle_and_the_new_pieces_keep_its_parameters()
    {
        var (service, source, approver) = Service();
        ElementInfo tray = El(1, "Pipes"), beam = El(10, "Structural Framing"), wall = El(20, "Walls");
        source.Next = new() { Raw(tray, beam) };
        service.RunTest("pipes-beams", 10);
        ElementInfo up = El(-1, "Pipes"), top = El(-2, "Pipes");
        source.Jump = new BypassPlan
        {
            Kind = "cableTray", LengthMm = 3000, RiseMm = 300, LeavesAtMm = 900, ReturnsAtMm = 2100, TopLengthMm = 600,
            Touched = { 1 }, Temporary = { -1, -2, -3 },
            // The new pieces touch each other and the piece not yet cut: neither counts. The wall does.
            Clashes = { Raw(up, top), Raw(up, tray), Raw(top, wall), Raw(wall, top) },
        };
        var obstacle = new ElementRef("", 10);

        BypassOutcome tried = service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 300);
        Assert.True(tried.ObstacleCleared);
        Assert.Equal(20, Assert.Single(tried.Hits).Id);
        Assert.Equal((45, 100), (tried.AngleDeg, tried.MarginMm));
        Assert.Equal("Workset", tried.Parameters[0]);
        Assert.Contains("Coperchio", tried.Parameters);
        Assert.False(tried.Applied);
        Assert.Null(source.Jumped);
        Assert.Throws<ArgumentException>(() => service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 0));
        Assert.Throws<ArgumentException>(() => service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 300, angleDeg: 5));

        source.Jump.Clashes.Add(Raw(top, beam));
        Assert.False(service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 300).ObstacleCleared);

        // Built only after the person at the model agrees.
        approver.Answer = Decision.Rejected;
        Assert.False(service.ApplyBypass("pipes-beams", 1, obstacle, 0, 0, 300).Applied);
        Assert.Null(source.Jumped);
        approver.Answer = Decision.Approved;
        // The offset asked for was too small for the fittings: the answer says so.
        source.Jump.RequestedRiseMm = 120;
        source.Jump.MinRiseMm = 300;
        source.Jump.MarginMm = 180;
        BypassOutcome raised = service.TryBypass("pipes-beams", 1, obstacle, 0, 0, 120);
        Assert.Equal((120d, 300d, 300d, 180d), (raised.RequestedRiseMm!.Value, raised.RiseMm, raised.MinRiseMm, raised.MarginMm));

        BypassOutcome done = service.ApplyBypass("pipes-beams", 1, obstacle, 0, 0, 300, 150, 30);
        Assert.True(done.Applied);
        Assert.Equal((150, 30), (source.Jumped!.MarginMm, source.Jumped.AngleDeg));
        Assert.Equal(4, done.Built!.Fittings.Count);
        Assert.Single(done.Built.NotCopied);
        Assert.Equal(2, approver.Asked);

        // Refused without asking when someone else holds the piece.
        source.Edit = new EditStatus { Shared = true, Held = { new HeldElement(1, "anna") } };
        Assert.Throws<InvalidOperationException>(() => service.ApplyBypass("pipes-beams", 1, obstacle, 0, 0, 300));
        Assert.Equal(2, approver.Asked);
    }

    [Fact]
    public void A_jump_over_several_pieces_in_line_says_what_goes_what_moves_and_how_deep_it_stays()
    {
        var (service, source, approver) = Service();
        ElementInfo pipe = El(1, "Pipes"), nextPipe = El(2, "Pipes"), beam = El(10, "Structural Framing"), wall = El(20, "Walls");
        source.Next = new() { Raw(pipe, beam) };
        service.RunTest("pipes-beams", 10);
        service.SetBuriedSettings(new BuriedSettings
        {
            Categories = { "Pipes" }, MinCoverMm = { new NetworkLimit { Value = 600 }, new NetworkLimit { Network = "Gas", Value = 900 } },
        });
        ElementInfo top = El(-2, "Pipes");
        source.Jump = new BypassPlan
        {
            Kind = "pipe", LengthMm = 5000, RiseMm = 300, LeavesAtMm = 2500, ReturnsAtMm = 3700, TopLengthMm = 600,
            Pieces = { 1, 2 }, Removed = { 5 }, Replaced = { 1, 2, 5 }, Touched = { 1, 2, 5, 7 }, Temporary = { -1, -2, -3 },
            Carried = { 7 }, ByHand = { 8 }, Lost = { 9 }, Network = "gas", CoverMm = 750,
            // The next piece in line is cut too: touching it is not a hit. The wall is.
            Clashes = { Raw(top, nextPipe), Raw(top, wall) },
        };
        BypassOutcome tried = service.TryBypass("pipes-beams", 1, new ElementRef("", 10), 0, 0, 300);
        Assert.Equal(20, Assert.Single(tried.Hits).Id);
        Assert.Equal(3, tried.NewSegments);
        Assert.Equal(new long[] { 1, 2 }, tried.Pieces);
        Assert.Equal((5L, 7L, 8L, 9L), (tried.Removed![0], tried.Carried![0], tried.ByHand![0], tried.Lost![0]));
        Assert.Equal(new[] { "Workset" }, tried.Parameters);              // pipes have no list of parameters of their own
        Assert.Equal((750d, 900d, false), (tried.CoverMm!.Value, tried.CoverRequiredMm!.Value, tried.CoverOk!.Value));

        source.Jump.Network = "Acqua";                                    // falls under the limit for every network
        Assert.True(service.TryBypass("pipes-beams", 1, new ElementRef("", 10), 0, 0, 300).CoverOk);
        source.Jump.Network = null;                                       // not a buried piece: nothing is said about depth
        BypassOutcome plain = service.TryBypass("pipes-beams", 1, new ElementRef("", 10), 0, 0, 300);
        Assert.Null(plain.CoverOk);
        Assert.Null(plain.Network);
        Assert.Empty(KeptParameters.Names("duct").Skip(1));
        Directory.Delete(source.Dir, true);
    }

    [Fact]
    public void The_parameters_to_keep_are_recognised_by_name()
    {
        foreach (string name in new[] { "Alimentazione", "COPERCHIO", "Finitura", "Impianto", "Posa", "Quantità", "quantita", "Scomparti", "N. setti", "Scomparti o setti", "Tipologia" })
            Assert.NotNull(KeptParameters.Find("cableTray", name));
        foreach (string name in new[] { "Disposable", "Settore", "Commenti", "Lunghezza" })
            Assert.Null(KeptParameters.Find("cableTray", name));
        Assert.Null(KeptParameters.Find("conduit", "Coperchio"));
        Assert.Null(KeptParameters.Find("conduit", "Scomparti o setti"));
        Assert.Equal("Tipologia", KeptParameters.Find("conduit", "Tipologia"));
        Assert.Equal(7, KeptParameters.Names("conduit").Count);
        Assert.Equal(9, KeptParameters.Names("cableTray").Count);
    }

    [Fact]
    public void The_assistant_is_told_to_name_elements_by_their_id()
    {
        var server = new McpServer((tool, args, progress) => new ToolAnswer("{}"));
        string init = server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{}}")!;
        Assert.Contains("give the element ids", init);
        Assert.All(Prompts.All, p => Assert.Contains("ID di Revit", p.Fill(p.Arguments.Where(a => a.Required).ToDictionary(a => a.Name, a => "x"))));
    }

    [Fact]
    public void Worksets_can_group_clashes_and_drive_rules()
    {
        var (service, source, approver) = Service();
        ElementInfo pipe = El(1, "Pipes"), beam = El(2, "Structural Framing"), other = El(3, "Pipes");
        pipe.Workset = "Meccanico";
        beam.Workset = "Strutture";
        source.Next = new() { Raw(pipe, beam), Raw(other, El(4, "Structural Framing")) };
        service.RunTest("pipes-beams", 10);

        List<GroupSummary> groups = service.Groups(new ClashFilter(), "workset");
        Assert.Contains(groups, g => g.Key == "Meccanico / Strutture" && g.Count == 1);
        Assert.Contains(groups, g => g.Key == "(no workset) / (no workset)");

        (Rule rule, RulePreview preview) = service.ProposeRule(Rule(Severity.Major, If("workset", "eq", "Strutture", "b")), "assistant");
        Assert.Equal(1, preview.Matches);
        service.RequestRuleApproval(rule.Id);
        Assert.Equal(1, approver.Asked);
        Assert.Single(service.Query(new ClashFilter { Severities = new() { Severity.Major } }));
    }

    // ---- repair at a distance ------------------------------------------

    [Fact]
    public async Task A_server_of_another_version_is_told_to_reinstall()
    {
        var (service, _, _) = Service();
        string pipeName = "clash-mcp-test-" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        Task host = Pipe.Host(pipeName, service, stop.Token);

        Assert.Contains("\"version\"", Pipe.Call(pipeName, "model_info", default).Json);
        PipeException refused = Assert.Throws<PipeException>(() => Pipe.Call(pipeName, "model_info", default, version: "0.0.1"));
        Assert.Contains("version 0.0.1", refused.Message);
        Assert.Contains("Installa.cmd", refused.Message);

        stop.Cancel();
        await host;
    }

    [Fact]
    public async Task The_diary_tells_what_ran_and_what_broke_but_not_the_data_of_the_model()
    {
        var (service, source, _) = Service();
        string file = Path.Combine(source.Dir, "log", "clash-mcp.log");
        string pipeName = "clash-mcp-test-" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        Task host = Pipe.Host(pipeName, service, stop.Token);
        Log.Start(file);
        try
        {
            source.Next = new() { Raw(El(1, "Pipes", system: "Segreto di commessa"), El(101, "Structural Framing")) };
            JsonElement Args(object o) => JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement;
            Pipe.Call(pipeName, "run_test", Args(new { name = "pipes-beams" }));
            Pipe.Call(pipeName, "list_clashes", default);
            Assert.Throws<PipeException>(() => Pipe.Call(pipeName, "run_test", Args(new { name = "nothing" })));
            source.Fail = new NotSupportedException("solid kernel failure");
            Assert.Throws<PipeException>(() => Pipe.Call(pipeName, "run_test", Args(new { name = "pipes-beams" })));
        }
        finally
        {
            Log.Stop();
            stop.Cancel();
            await host;
        }

        string text = File.ReadAllText(file);
        Assert.Contains("list_clashes: fatto in", text);
        Assert.Contains("ricerca 'pipes-beams' (hard): ", text);
        Assert.Contains("1 nuove", text);
        Assert.Contains("run_test: rifiutato, No test named", text);
        Assert.Contains("NotSupportedException: solid kernel failure", text);
        Assert.Contains("   at ", text); // the place in the code, which is what a repair needs
        Assert.DoesNotContain("Segreto di commessa", text);

        // Off again: nothing more is written.
        Log.Write("scritto a diario spento");
        Assert.DoesNotContain("diario spento", File.ReadAllText(file));
    }

    // ---- bundle --------------------------------------------------------

    [Fact]
    public void The_bundle_manifest_matches_what_the_server_serves()
    {
        JsonElement manifest = JsonDocument.Parse(Manifest.Build().ToJsonString()).RootElement;
        foreach (string field in new[] { "manifest_version", "name", "version", "description", "author", "server" })
            Assert.True(manifest.TryGetProperty(field, out _), field);
        Assert.Equal(BuildInfo.Version, manifest.GetProperty("version").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", BuildInfo.Version);
        Assert.Equal("binary", manifest.GetProperty("server").GetProperty("type").GetString());
        Assert.EndsWith(manifest.GetProperty("server").GetProperty("entry_point").GetString()!,
            manifest.GetProperty("server").GetProperty("mcp_config").GetProperty("command").GetString());
        Assert.Equal(Tools.All.Select(t => t.Name), manifest.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()));
    }
}
