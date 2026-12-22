using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClashMcp.Core;

/// <summary>
/// The local channel between the add-in, which owns the register, and the MCP server process.
/// One request per connection, one JSON line each way; while a long tool runs, the add-in may
/// send lines that only tell how far it is before the answer. The pipe accepts the current user only.
/// </summary>
public static class Pipe
{
    public const string DefaultName = "clash-mcp";
    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Serves tool calls until the token is cancelled.</summary>
    public static async Task Host(string pipeName, ClashService service, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                pipe.Dispose();
                return;
            }
            _ = Task.Run(() => Serve(pipe, service), CancellationToken.None);
        }
    }

    static void Serve(NamedPipeServerStream pipe, ClashService service)
    {
        try
        {
            using (pipe)
            {
                using var reader = new StreamReader(pipe, Utf8, false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(pipe, Utf8, 4096, leaveOpen: true);
                string? line = reader.ReadLine();
                if (line is null) return;
                string answer = Answer(line, service, (done, total) =>
                {
                    writer.WriteLine(new JsonObject { ["progress"] = done, ["total"] = total }.ToJsonString());
                    writer.Flush();
                });
                writer.WriteLine(answer);
                writer.Flush();
            }
        }
        catch (IOException)
        {
            // The client went away; there is nobody to tell.
        }
    }

    static string Answer(string line, ClashService service, Action<int, int> progress)
    {
        try
        {
            using JsonDocument request = JsonDocument.Parse(line);
            string tool = request.RootElement.GetProperty("tool").GetString() ?? "";
            JsonElement args = request.RootElement.TryGetProperty("args", out JsonElement a) ? a : default;
            object? result = Tools.Call(service, tool, args, progress);
            var answer = new JsonObject { ["ok"] = true };
            if (result is Pictured pictured)
            {
                result = pictured.Value;
                answer["image"] = new JsonObject { ["mimeType"] = pictured.Image.MimeType, ["data"] = Convert.ToBase64String(pictured.Image.Data) };
            }
            answer["result"] = JsonSerializer.SerializeToNode(result, Json.Options);
            return answer.ToJsonString();
        }
        catch (Exception e)
        {
            return new JsonObject { ["ok"] = false, ["error"] = e.Message }.ToJsonString();
        }
    }

    /// <summary>Sends one tool call and returns its result. Throws PipeException on failure.</summary>
    /// <param name="progress">Called with (done, total) while a long tool runs.</param>
    public static ToolAnswer Call(string pipeName, string tool, JsonElement args, Action<int, int>? progress = null, int connectTimeoutMs = 2000)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        try
        {
            pipe.Connect(connectTimeoutMs);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            throw new PipeException("The clash register is not reachable: the modelling program is not running with the Clash-MCP add-in loaded, or it is busy in a dialog.");
        }
        using var reader = new StreamReader(pipe, Utf8, false, 4096, leaveOpen: true);
        using var writer = new StreamWriter(pipe, Utf8, 4096, leaveOpen: true);
        var request = new JsonObject { ["tool"] = tool };
        if (args.ValueKind == JsonValueKind.Object) request["args"] = JsonNode.Parse(args.GetRawText());
        writer.WriteLine(request.ToJsonString());
        writer.Flush();
        while (true)
        {
            string line = reader.ReadLine() ?? throw new PipeException("The add-in closed the connection without answering.");
            using JsonDocument answer = JsonDocument.Parse(line);
            JsonElement root = answer.RootElement;
            if (!root.TryGetProperty("ok", out JsonElement ok))
            {
                if (progress is not null && root.TryGetProperty("progress", out JsonElement done) && root.TryGetProperty("total", out JsonElement total))
                    progress(done.GetInt32(), total.GetInt32());
                continue;
            }
            if (!ok.GetBoolean()) throw new PipeException(root.GetProperty("error").GetString() ?? "Unknown error.");
            ToolImage? image = root.TryGetProperty("image", out JsonElement i)
                ? new ToolImage(i.GetProperty("mimeType").GetString() ?? "image/png", i.GetProperty("data").GetString() ?? "")
                : null;
            return new ToolAnswer(root.GetProperty("result").GetRawText(), image);
        }
    }
}

/// <summary>A picture as it travels to the assistant: base-64 data and its type.</summary>
public sealed record ToolImage(string MimeType, string Data);

/// <summary>The result of a tool call: its JSON and, for some tools, a picture.</summary>
public sealed record ToolAnswer(string Json, ToolImage? Image = null);

public sealed class PipeException : Exception
{
    public PipeException(string message) : base(message) { }
}
