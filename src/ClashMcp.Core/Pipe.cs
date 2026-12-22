using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClashMcp.Core;

/// <summary>
/// The local channel between the add-in, which owns the register, and the MCP server process.
/// One request per connection, one JSON line each way. The pipe accepts the current user only.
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
                writer.WriteLine(Answer(line, service));
                writer.Flush();
            }
        }
        catch (IOException)
        {
            // The client went away; there is nobody to tell.
        }
    }

    static string Answer(string line, ClashService service)
    {
        try
        {
            using JsonDocument request = JsonDocument.Parse(line);
            string tool = request.RootElement.GetProperty("tool").GetString() ?? "";
            JsonElement args = request.RootElement.TryGetProperty("args", out JsonElement a) ? a : default;
            object? result = Tools.Call(service, tool, args);
            return new JsonObject { ["ok"] = true, ["result"] = JsonSerializer.SerializeToNode(result, Json.Options) }.ToJsonString();
        }
        catch (Exception e)
        {
            return new JsonObject { ["ok"] = false, ["error"] = e.Message }.ToJsonString();
        }
    }

    /// <summary>Sends one tool call and returns the JSON of its result. Throws PipeException on failure.</summary>
    public static string Call(string pipeName, string tool, JsonElement args, int connectTimeoutMs = 2000)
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
        string line = reader.ReadLine() ?? throw new PipeException("The add-in closed the connection without answering.");
        using JsonDocument answer = JsonDocument.Parse(line);
        if (!answer.RootElement.GetProperty("ok").GetBoolean())
            throw new PipeException(answer.RootElement.GetProperty("error").GetString() ?? "Unknown error.");
        return answer.RootElement.GetProperty("result").GetRawText();
    }
}

public sealed class PipeException : Exception
{
    public PipeException(string message) : base(message) { }
}
