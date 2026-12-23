using System.Reflection;

namespace ClashMcp.Core;

/// <summary>The version this code was built as. The server and the add-in each carry their own copy and must agree.</summary>
public static class BuildInfo
{
    public static readonly string Version = Read();

    static string Read()
    {
        Assembly assembly = typeof(BuildInfo).Assembly;
        string? text = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(text)) return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        int plus = text.IndexOf('+'); // a build may add the commit after a plus sign
        return plus < 0 ? text : text[..plus];
    }
}

/// <summary>
/// A plain text diary of what the add-in does, kept on the computer of the person who uses it, so
/// that a problem can be reported by sending a file. It records which tool ran, how long it took
/// and what went wrong, with the full error. It does not record the arguments of the tools nor
/// their results, which hold the data of the model. Off until Start is called; writing never throws.
/// </summary>
public static class Log
{
    const long MaxBytes = 1_000_000;
    static readonly object Gate = new();
    static string? _path;

    /// <summary>The file being written, or null when the diary is off.</summary>
    public static string? Path => _path;

    /// <summary>The place of the diary for the current user.</summary>
    public static string DefaultPath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clash-MCP", "log", "clash-mcp.log");

    /// <summary>Starts writing to the file. A file grown past a megabyte is kept once as ".vecchio" and started again.</summary>
    public static void Start(string path)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".vecchio", overwrite: true);
                _path = path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _path = null;
            }
        }
    }

    public static void Stop()
    {
        lock (Gate) _path = null;
    }

    public static void Write(string text)
    {
        lock (Gate)
        {
            if (_path is null) return;
            try
            {
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A diary that cannot be written must not stop the work it describes.
            }
        }
    }

    /// <summary>The last lines of the diary, oldest first. Empty when the diary is off.</summary>
    public static List<string> Tail(int count)
    {
        lock (Gate)
        {
            try
            {
                if (_path is null || !File.Exists(_path)) return new List<string>();
                string[] lines = File.ReadAllLines(_path);
                return lines.Skip(Math.Max(0, lines.Length - count)).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new List<string>();
            }
        }
    }

    /// <summary>The last line of the diary that contains the text, or null.</summary>
    public static string? LastLine(string contains)
    {
        lock (Gate)
        {
            try
            {
                if (_path is null || !File.Exists(_path)) return null;
                return File.ReadLines(_path).LastOrDefault(l => l.Contains(contains, StringComparison.Ordinal));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Records an error in full, with where in the code it happened.</summary>
    public static void Error(string where, Exception e) => Write($"ERRORE in {where}: {e}");
}
