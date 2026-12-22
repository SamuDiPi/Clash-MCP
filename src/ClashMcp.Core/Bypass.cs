using System.Globalization;
using System.Text;

namespace ClashMcp.Core;

/// <summary>
/// A jump over an obstacle: a straight cable tray or conduit is cut in two places, the part between
/// them is rebuilt aside of the obstacle, and ramps with fittings join it to what stays.
/// </summary>
public sealed class BypassRequest
{
    /// <summary>The straight piece to cut, in the host model.</summary>
    public long Id { get; set; }
    public ElementRef Obstacle { get; set; } = new("", 0);
    /// <summary>Where the raised part goes, from the axis of the piece. Only the part across the piece counts.</summary>
    public double DxMm { get; set; }
    public double DyMm { get; set; }
    public double DzMm { get; set; }
    /// <summary>How far before and after the obstacle the raised part runs.</summary>
    public double MarginMm { get; set; }
    /// <summary>Angle of the ramps with the piece: 90 is a square step.</summary>
    public double AngleDeg { get; set; }
}

/// <summary>What the model source worked out for a jump, before anything is built.</summary>
public sealed class BypassPlan
{
    /// <summary>"cableTray" or "conduit".</summary>
    public string Kind { get; set; } = "";
    public double LengthMm { get; set; }
    public double RiseMm { get; set; }
    /// <summary>Distances along the piece, from its start, where it leaves its line and where it is back on it.</summary>
    public double LeavesAtMm { get; set; }
    public double ReturnsAtMm { get; set; }
    public double TopLengthMm { get; set; }
    /// <summary>Existing elements the jump changes: the piece and what is joined to its far end.</summary>
    public List<long> Touched { get; set; } = new();
    /// <summary>Ids the new straight pieces had while the jump was tried. They no longer exist.</summary>
    public List<long> Temporary { get; set; } = new();
    public List<RawClash> Clashes { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

/// <summary>What was built.</summary>
public sealed class BypassResult
{
    public List<long> Segments { get; set; } = new();
    public List<long> Fittings { get; set; } = new();
    /// <summary>Names of the parameters written on the new elements.</summary>
    public List<string> Copied { get; set; } = new();
    /// <summary>"name → id" for each parameter a new element does not have or does not let write.</summary>
    public List<string> NotCopied { get; set; } = new();
    /// <summary>Parameters to keep that the piece itself does not have.</summary>
    public List<string> Absent { get; set; } = new();
}

/// <summary>What a jump would do, and what it did when it was applied.</summary>
public sealed class BypassOutcome
{
    public long Id { get; set; }
    public long Obstacle { get; set; }
    public string Kind { get; set; } = "";
    public double LengthMm { get; set; }
    public double RiseMm { get; set; }
    public double LeavesAtMm { get; set; }
    public double ReturnsAtMm { get; set; }
    public double TopLengthMm { get; set; }
    public double MarginMm { get; set; }
    public double AngleDeg { get; set; }
    /// <summary>True when the new straight pieces do not touch the obstacle.</summary>
    public bool ObstacleCleared { get; set; }
    /// <summary>What the new straight pieces would touch. The fittings are not part of the trial.</summary>
    public List<ElementInfo> Hits { get; set; } = new();
    /// <summary>The parameters the new elements take from the piece.</summary>
    public List<string> Parameters { get; set; } = new();
    public List<string>? Warnings { get; set; }
    public EditStatus? Edit { get; set; }
    public bool Applied { get; set; }
    public string? UserDecision { get; set; }
    public BypassResult? Built { get; set; }
}

/// <summary>
/// The parameters a new piece or fitting takes from the tray or conduit it is joined to.
/// They are recognised by the words in their name, whatever the capitals and the accents.
/// </summary>
public static class KeptParameters
{
    static readonly (string Name, string[] Words)[] Tray =
    {
        ("Alimentazione", new[] { "aliment" }), ("Coperchio", new[] { "coperchi" }), ("Finitura", new[] { "finitur" }),
        ("Impianto", new[] { "impiant" }), ("Posa", new[] { "posa" }), ("Quantità", new[] { "quantit" }),
        ("Scomparti o setti", new[] { "scompart", "setti.", "setto." }), ("Tipologia", new[] { "tipologi" }),
    };

    // A word ending with a full stop must be the whole word: "setto" is not "settore".
    static readonly HashSet<string> NotForConduits = new() { "Coperchio", "Scomparti o setti" };

    static IEnumerable<(string Name, string[] Words)> For(string kind) =>
        kind == "conduit" ? Tray.Where(t => !NotForConduits.Contains(t.Name)) : Tray;

    /// <summary>The names to keep, the workset first.</summary>
    public static List<string> Names(string kind) => new[] { "Workset" }.Concat(For(kind).Select(t => t.Name)).ToList();

    /// <summary>The name to keep that this parameter stands for, or null when it is not one to keep.</summary>
    public static string? Find(string kind, string parameterName)
    {
        string[] words = Words(parameterName);
        foreach ((string name, string[] starts) in For(kind))
            if (words.Any(w => starts.Any(s => s.EndsWith('.') ? w == s.TrimEnd('.') : w.StartsWith(s, StringComparison.Ordinal)))) return name;
        return null;
    }

    static string[] Words(string text)
    {
        var plain = new StringBuilder();
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            plain.Append(char.IsLetter(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
