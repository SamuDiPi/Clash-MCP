using System.Text.RegularExpressions;

namespace ClashMcp.Core;

/// <summary>One version in the list of what is new: its number, the day it came out and its points in Italian.</summary>
public sealed record Release(string Version, string Date, IReadOnlyList<string> News);

/// <summary>
/// What is new in each version, read from CHANGELOG.md, which is built into this library so that the
/// connector can answer "what is new?" with no Revit open and no file to look for.
/// </summary>
public static class Changelog
{
    static readonly Regex Heading = new(@"^##\s+(\d+\.\d+\.\d+(?:-[A-Za-z]+\.\d+)?)\s+-\s+(.+?)\s*$", RegexOptions.CultureInvariant);
    static readonly Regex Number = new(@"^v?(\d+)\.(\d+)\.(\d+)(?:-[A-Za-z]+\.(\d+))?$", RegexOptions.CultureInvariant);

    // Declared after the patterns: static fields are filled in the order they are written.
    public static readonly IReadOnlyList<Release> All = Load();

    static IReadOnlyList<Release> Load()
    {
        using Stream? stream = typeof(Changelog).Assembly.GetManifestResourceStream("ClashMcp.Core.CHANGELOG.md");
        if (stream is null) return Array.Empty<Release>();
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>The versions in the text, in the order written (most recent first). Lines that are not a heading or a point are skipped.</summary>
    public static IReadOnlyList<Release> Parse(string text)
    {
        var releases = new List<Release>();
        string? version = null, date = null;
        var news = new List<string>();
        void Close()
        {
            if (version is not null) releases.Add(new Release(version, date!, news.ToList()));
            news.Clear();
        }
        foreach (string raw in text.Replace("\r", "").Split('\n'))
        {
            Match m = Heading.Match(raw);
            if (m.Success)
            {
                Close();
                version = m.Groups[1].Value;
                date = m.Groups[2].Value;
            }
            else if (raw.StartsWith("## ", StringComparison.Ordinal))
            {
                Close();
                version = null;
            }
            else if (version is not null && raw.StartsWith("- ", StringComparison.Ordinal))
                news.Add(raw[2..].Trim());
            else if (version is not null && news.Count > 0 && raw.StartsWith("  ", StringComparison.Ordinal) && raw.Trim().Length > 0)
                news[^1] += " " + raw.Trim();
        }
        Close();
        return releases;
    }

    /// <summary>
    /// Orders two versions: 1.2.3 after 1.2.3-beta.4, beta.10 after beta.9. Returns null when either is
    /// not a version number.
    /// </summary>
    public static int? Compare(string a, string b)
    {
        long[]? x = Key(a), y = Key(b);
        if (x is null || y is null) return null;
        for (int i = 0; i < x.Length; i++)
            if (x[i] != y[i]) return x[i].CompareTo(y[i]);
        return 0;
    }

    static long[]? Key(string version)
    {
        Match m = Number.Match(version.Trim());
        if (!m.Success) return null;
        bool final = !m.Groups[4].Success;
        return new[]
        {
            long.Parse(m.Groups[1].Value), long.Parse(m.Groups[2].Value), long.Parse(m.Groups[3].Value),
            final ? 1L : 0L, final ? 0L : long.Parse(m.Groups[4].Value),
        };
    }

    /// <summary>
    /// The answer to "what is new?". With since, every version after it up to the installed one;
    /// without, the installed version only.
    /// </summary>
    public static object WhatsNew(string? since, IReadOnlyList<Release>? releases = null, string? installed = null)
    {
        releases ??= All;
        installed ??= BuildInfo.Version;
        List<Release> upToInstalled = releases.Where(r => (Compare(r.Version, installed) ?? 1) <= 0).ToList();
        string? note = null;
        List<Release> chosen;
        if (string.IsNullOrWhiteSpace(since))
            chosen = upToInstalled.Where(r => r.Version == installed).ToList();
        else if (Compare(since, installed) is null)
        {
            chosen = upToInstalled.Where(r => r.Version == installed).ToList();
            note = $"'{since}' is not a version number like 0.8.0-beta.1: showing the installed version only.";
        }
        else
        {
            chosen = upToInstalled.Where(r => Compare(r.Version, since) > 0).ToList();
            if (chosen.Count == 0) note = $"Nothing is newer than {since}: the installed version is {installed}.";
        }
        if (chosen.Count == 0 && note is null) note = $"The list of what is new has nothing for the installed version {installed}.";
        return new
        {
            installed,
            releases = chosen.Select(r => new { version = r.Version, date = r.Date, news = r.News }).ToList(),
            older = upToInstalled.Count - chosen.Count,
            note,
        };
    }
}
