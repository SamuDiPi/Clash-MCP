using System.Diagnostics;
using System.Text.Json;

namespace ClashMcp.Core;

/// <summary>One Revit open on this computer with the add-in loaded: the channel to reach it and the model it has open.</summary>
public sealed class SessionInfo
{
    public int Pid { get; set; }
    public string Pipe { get; set; } = "";
    public string Revit { get; set; } = "";
    /// <summary>The title of the model open and active in that Revit, or null when none is open.</summary>
    public string? Model { get; set; }
    public string User { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime Seen { get; set; }
}

/// <summary>
/// The Revit sessions open on this computer. Each add-in writes a small file with its channel and its
/// model in a folder of the user, and takes it away when Revit closes; the server reads the folder to
/// know whom to talk to. A file left by a Revit that stopped without closing is removed when read.
/// </summary>
public static class Sessions
{
    public static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clash-MCP", "sessioni");

    /// <summary>The folder; tests point it elsewhere.</summary>
    public static string Dir { get; set; } = DefaultDir;

    public static string PipeOf(int pid) => $"{Pipe.DefaultName}-{pid}";

    static string FileOf(int pid) => Path.Combine(Dir, $"{pid}.json");

    /// <summary>Writes or rewrites the file of this session.</summary>
    public static void Write(SessionInfo session)
    {
        Directory.CreateDirectory(Dir);
        session.Seen = DateTime.UtcNow;
        string path = FileOf(session.Pid), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(session, Json.Options));
        File.Move(temp, path, overwrite: true);
    }

    public static void Remove(int pid)
    {
        try { File.Delete(FileOf(pid)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Whether the process that wrote a file is still running.</summary>
    public static Func<int, bool> Alive { get; set; } = pid =>
    {
        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    };

    /// <summary>The sessions open now, the oldest first. Files of sessions that ended are removed.</summary>
    public static List<SessionInfo> List()
    {
        var list = new List<SessionInfo>();
        if (!Directory.Exists(Dir)) return list;
        foreach (string file in Directory.GetFiles(Dir, "*.json"))
        {
            SessionInfo? s;
            try { s = JsonSerializer.Deserialize<SessionInfo>(File.ReadAllText(file), Json.Options); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { continue; }
            if (s is null || s.Pid <= 0 || s.Pipe.Length == 0) continue;
            if (!Alive(s.Pid))
            {
                Remove(s.Pid);
                continue;
            }
            list.Add(s);
        }
        return list.OrderBy(s => s.Started).ThenBy(s => s.Pid).ToList();
    }

    /// <summary>
    /// Finds the session the user means: by its number in the list (from 1), by the title of its model
    /// (whole or part, case ignored) or by its process id.
    /// </summary>
    public static SessionInfo Find(IReadOnlyList<SessionInfo> sessions, string which)
    {
        which = (which ?? "").Trim();
        if (which.Length == 0) throw new ArgumentException("Say which Revit: its number in the list, or the name of its model.");
        if (int.TryParse(which, out int n))
        {
            if (n >= 1 && n <= sessions.Count) return sessions[n - 1];
            if (sessions.FirstOrDefault(s => s.Pid == n) is SessionInfo byPid) return byPid;
        }
        List<SessionInfo> exact = sessions.Where(s => string.Equals(s.Model, which, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1) return exact[0];
        List<SessionInfo> part = sessions.Where(s => s.Model?.Contains(which, StringComparison.OrdinalIgnoreCase) == true).ToList();
        if (part.Count == 1) return part[0];
        throw new ArgumentException(part.Count > 1
            ? $"More than one Revit has a model with '{which}' in its name: give its number in the list."
            : $"No open Revit has a model named like '{which}'. Open ones: {Describe(sessions)}.");
    }

    public static string Describe(IReadOnlyList<SessionInfo> sessions) =>
        sessions.Count == 0 ? "none" : string.Join("; ", sessions.Select((s, i) => $"{i + 1}) {s.Model ?? "no model open"} (Revit {s.Revit})"));
}

/// <summary>
/// Decides which Revit receives each call of the assistant. With one Revit open it is that one; with
/// more, the one the user chose, and until a choice is made the call is refused with the list.
/// list_sessions, choose_session and the fixed-text tools (Tools.Local) are answered here, without any Revit.
/// </summary>
public sealed class SessionRouter
{
    readonly Func<string, string, JsonElement, Action<int, int>?, ToolAnswer> _send;
    int? _chosen;

    /// <param name="send">Sends a call on the given channel: (pipe, tool, arguments, progress).</param>
    public SessionRouter(Func<string, string, JsonElement, Action<int, int>?, ToolAnswer> send) => _send = send;

    public ToolAnswer Call(string tool, JsonElement args, Action<int, int>? progress)
    {
        // Fixed text needs no Revit: the service is not used by these tools.
        if (Tools.Local.Contains(tool)) return Answer(Tools.Call(null!, tool, args));
        List<SessionInfo> open = Sessions.List();
        if (tool == "list_sessions") return Answer(ListAnswer(open));
        if (tool == "choose_session")
        {
            if (open.Count == 0) throw new PipeException(NotRunning);
            SessionInfo s = Sessions.Find(open, args.ValueKind == JsonValueKind.Object ? args.Str("which") ?? "" : "");
            _chosen = s.Pid;
            return Answer(new { chosen = Shape(s, open.IndexOf(s) + 1, true), note = "From now on every request goes to this Revit, until another is chosen or it is closed." });
        }

        SessionInfo target;
        if (open.Count == 0) throw new PipeException(NotRunning);
        if (_chosen is int pid && open.FirstOrDefault(s => s.Pid == pid) is SessionInfo chosen) target = chosen;
        else if (open.Count == 1) target = open[0];
        else
        {
            _chosen = null;
            throw new PipeException($"{open.Count} Revit sessions with Clash-MCP are open: {Sessions.Describe(open)}. " +
                                    "Ask the user which model to work on, then call choose_session with its number or name, and repeat the request.");
        }
        return _send(target.Pipe, tool, args, progress);
    }

    const string NotRunning = "The clash register is not reachable: Revit is not running with the Clash-MCP add-in loaded.";

    object ListAnswer(List<SessionInfo> open) => new
    {
        sessions = open.Select((s, i) => Shape(s, i + 1, s.Pid == _chosen || open.Count == 1)).ToList(),
        note = open.Count switch
        {
            0 => "No Revit with Clash-MCP is open.",
            1 => "One Revit is open: every request goes to it.",
            _ => _chosen is null ? "Several Revit are open and none is chosen: ask the user which model, then call choose_session." : "Requests go to the chosen one.",
        },
    };

    static object Shape(SessionInfo s, int number, bool inUse) => new { number, model = s.Model, revit = s.Revit, user = s.User, started = s.Started, inUse };

    static ToolAnswer Answer(object? value) => new(JsonSerializer.Serialize(value, Json.Options));
}
