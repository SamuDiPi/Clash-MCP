using System.Text.Json;
using ClashMcp.Core;
using ClashMcp.Server;
using static ClashMcp.Tests.Make;

namespace ClashMcp.Tests;

/// <summary>The whole chain an assistant uses: MCP messages, pipe, tool table, register.</summary>
public class ServerTests
{
    static JsonElement Send(McpServer server, object message)
    {
        string? answer = server.Handle(JsonSerializer.Serialize(message));
        Assert.NotNull(answer);
        return JsonDocument.Parse(answer!).RootElement;
    }

    /// <summary>Calls a tool and returns the parsed text of its answer.</summary>
    static (JsonElement Result, bool IsError, string Text) Tool(McpServer server, string name, object arguments)
    {
        JsonElement answer = Send(server, new { jsonrpc = "2.0", id = 7, method = "tools/call", @params = new { name, arguments } });
        JsonElement result = answer.GetProperty("result");
        string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        bool isError = result.TryGetProperty("isError", out JsonElement e) && e.GetBoolean();
        return (isError ? default : JsonDocument.Parse(text).RootElement, isError, text);
    }

    [Fact]
    public async Task An_assistant_can_go_from_a_test_to_an_approved_rule_through_the_pipe()
    {
        var (service, source, approver) = Service();
        string pipeName = "clash-mcp-test-" + Guid.NewGuid().ToString("N");
        using var stop = new CancellationTokenSource();
        Task host = Pipe.Host(pipeName, service, stop.Token);
        var server = new McpServer((tool, args, progress) => Pipe.Call(pipeName, tool, args, progress));

        JsonElement init = Send(server, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { protocolVersion = "2025-03-26" } });
        Assert.Equal("2025-03-26", init.GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Null(server.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));

        JsonElement tools = Send(server, new { jsonrpc = "2.0", id = 2, method = "tools/list" }).GetProperty("result").GetProperty("tools");
        Assert.Equal(Tools.All.Count, tools.GetArrayLength());
        Assert.All(tools.EnumerateArray(), t => Assert.Equal("object", t.GetProperty("inputSchema").GetProperty("type").GetString()));

        Assert.False(Tool(server, "save_test", new { name = "ducts", categoriesA = new[] { "Ducts" }, categoriesB = new[] { "Walls" }, minVolumeCm3 = 5 }).IsError);
        source.Next = new()
        {
            Raw(El(1, "Ducts", "Supply Air", 400), El(2, "Walls", parameters: ("Fire Rating", "REI 120"))),
            Raw(El(3, "Ducts", "Supply Air", 400), El(4, "Walls")),
        };
        JsonElement run = Tool(server, "run_test", new { name = "ducts" }).Result;
        Assert.Equal(2, run.GetProperty("found").GetInt32());

        JsonElement list = Tool(server, "list_clashes", new { severity = new[] { "Unclassified" } }).Result;
        Assert.Equal(2, list.GetProperty("total").GetInt32());
        Assert.Equal("Ducts", list.GetProperty("clashes")[0].GetProperty("a").GetProperty("category").GetString());

        JsonElement proposed = Tool(server, "propose_rule", new
        {
            name = "Ducts through rated walls",
            reason = "A duct through a fire-rated wall needs a damper: always to be checked.",
            severity = "critical",
            conditions = new object[]
            {
                new { side = "A", field = "category", op = "eq", value = "Ducts" },
                new { side = "b", field = "param:Fire Rating", op = "contains", value = "REI" },
            },
        }).Result;
        string id = proposed.GetProperty("rule").GetProperty("id").GetString()!;
        Assert.Equal(1, proposed.GetProperty("preview").GetProperty("matches").GetInt32());

        JsonElement decision = Tool(server, "request_rule_approval", new { id }).Result;
        Assert.Equal("Approved", decision.GetProperty("userDecision").GetString());
        Assert.Equal(1, approver.Asked);

        JsonElement critical = Tool(server, "list_clashes", new { severity = "Critical" }).Result;
        Assert.Equal(id, critical.GetProperty("clashes")[0].GetProperty("rule").GetString());

        var bad = Tool(server, "run_test", new { name = "nothing" });
        Assert.True(bad.IsError);
        Assert.Contains("No test named", bad.Text);
        Assert.True(Tool(server, "list_clashes", new { severity = "Terrible" }).IsError);

        JsonElement unknown = Send(server, new { jsonrpc = "2.0", id = 9, method = "tools/call", @params = new { name = "format_disk" } });
        Assert.Equal(-32602, unknown.GetProperty("error").GetProperty("code").GetInt32());

        stop.Cancel();
        await host;
    }

    [Fact]
    public void Without_the_add_in_a_call_explains_what_is_missing()
    {
        var server = new McpServer((tool, args, progress) => Pipe.Call("clash-mcp-nobody-" + Guid.NewGuid().ToString("N"), tool, args, progress, connectTimeoutMs: 200));
        var answer = Tool(server, "model_info", new { });
        Assert.True(answer.IsError);
        Assert.Contains("not reachable", answer.Text);
    }

    [Fact]
    public void Broken_input_gets_a_protocol_error_and_not_a_crash()
    {
        var server = new McpServer((tool, args, progress) => new ToolAnswer("{}"));
        Assert.Contains("-32700", server.Handle("{not json"));
        Assert.Contains("-32601", server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"resources/list\"}"));
        Assert.Equal("{}", JsonDocument.Parse(server.Handle("{\"jsonrpc\":\"2.0\",\"id\":\"x\",\"method\":\"ping\"}")!).RootElement.GetProperty("result").GetRawText());

        var output = new StringWriter();
        server.Run(new StringReader("\n{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\n{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\"}\n"), output);
        Assert.Single(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }
}
