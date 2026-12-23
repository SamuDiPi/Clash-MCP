using System.Globalization;
using System.Text;

namespace ClashMcp.Core;

/// <summary>
/// A jump over an obstacle: a straight cable tray, conduit, pipe or duct is cut in two places, the part
/// between them is rebuilt aside of the obstacle, and ramps with fittings join it to what stays.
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
    /// <summary>The saved limits for buried networks: with them the depth of the raised part is measured.</summary>
    public BuriedSettings? Buried { get; set; }
    /// <summary>Other obstacles in the same stretch: one jump gets past all of them.</summary>
    public List<ElementRef> MoreObstacles { get; set; } = new();
    /// <summary>Instead of an offset: over, under, left or right; the offset is then worked out from the obstacles.</summary>
    public string? Direction { get; set; }
    /// <summary>With a direction: the distance to keep between the piece and the obstacles. Given by the user.</summary>
    public double? ClearanceMm { get; set; }

    public BypassRequest Toward(string direction)
    {
        var copy = (BypassRequest)MemberwiseClone();
        copy.Direction = direction;
        return copy;
    }
}

/// <summary>One of the directions tried when the jump is asked with direction auto.</summary>
public sealed class BypassChoice
{
    public string Direction { get; set; } = "";
    public double? RiseMm { get; set; }
    public int? Hits { get; set; }
    public bool? ObstacleCleared { get; set; }
    public string? Error { get; set; }
}

/// <summary>What the model source worked out for a jump, before anything is built.</summary>
public sealed class BypassPlan
{
    /// <summary>"cableTray", "conduit", "pipe" or "duct".</summary>
    public string Kind { get; set; } = "";
    /// <summary>The direction the jump goes, when it was asked by direction.</summary>
    public string? Direction { get; set; }
    /// <summary>The length of the line the jump is made in: the piece, and those in line with it that were taken in.</summary>
    public double LengthMm { get; set; }
    public double RiseMm { get; set; }
    /// <summary>The offset asked for, when it was raised to the least that leaves a straight piece between the fittings of each ramp.</summary>
    public double? RequestedRiseMm { get; set; }
    /// <summary>The least offset that keeps the run joined with these fittings, and how much of a straight piece each fitting takes.</summary>
    public double MinRiseMm { get; set; }
    public double FittingMm { get; set; }
    /// <summary>The margin used: more than asked when the two fittings of the raised part would not fit.</summary>
    public double MarginMm { get; set; }
    /// <summary>Distances along the line, from its start, where it leaves its line and where it is back on it.</summary>
    public double LeavesAtMm { get; set; }
    public double ReturnsAtMm { get; set; }
    public double TopLengthMm { get; set; }
    /// <summary>Existing elements the jump changes: the piece and what is joined to its far end.</summary>
    public List<long> Touched { get; set; } = new();
    /// <summary>The straight pieces in one line the jump is made in, in order. One, when the jump fits in the piece.</summary>
    public List<long> Pieces { get; set; } = new();
    /// <summary>What is deleted: the couplings between those pieces and the pieces that lie whole inside the jump.</summary>
    public List<long> Removed { get; set; } = new();
    /// <summary>Existing elements whose shape goes away or is cut: touching them in the trial does not count.</summary>
    public List<long> Replaced { get; set; } = new();
    /// <summary>Boxes and devices fixed on, or sitting on, the part that is raised: they move with it.</summary>
    public List<long> Carried { get; set; } = new();
    /// <summary>Those on the ramps: no single move puts them right, they are placed by hand.</summary>
    public List<long> ByHand { get; set; } = new();
    /// <summary>Those fixed on a piece that is deleted: the modelling program deletes them with it.</summary>
    public List<long> Lost { get; set; } = new();
    /// <summary>For a buried piece: its network, and the depth of the top of the raised part below the ground.</summary>
    public string? Network { get; set; }
    public double? CoverMm { get; set; }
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
    public List<long> Removed { get; set; } = new();
    /// <summary>Elements moved onto the raised part, and those the modelling program did not let move.</summary>
    public List<long> Carried { get; set; } = new();
    public List<long> NotCarried { get; set; } = new();
    /// <summary>How to undo this change: kept by the register in its history, never sent to the assistant.</summary>
    [global::System.Text.Json.Serialization.JsonIgnore]
    public UndoData? Undo { get; set; }
}

/// <summary>What a jump would do, and what it did when it was applied.</summary>
public sealed class BypassOutcome
{
    public long Id { get; set; }
    public long Obstacle { get; set; }
    public List<ElementRef>? MoreObstacles { get; set; }
    public string Kind { get; set; } = "";
    /// <summary>Set when the jump was asked by direction: where it goes, and the distance kept from the obstacles.</summary>
    public string? Direction { get; set; }
    public double? ClearanceMm { get; set; }
    /// <summary>With direction auto: every direction tried, the chosen one first.</summary>
    public List<BypassChoice>? Alternatives { get; set; }
    public double LengthMm { get; set; }
    public double RiseMm { get; set; }
    /// <summary>Set when the offset asked for was too small for the fittings and was raised to MinRiseMm.</summary>
    public double? RequestedRiseMm { get; set; }
    public double MinRiseMm { get; set; }
    public double FittingMm { get; set; }
    public double LeavesAtMm { get; set; }
    public double ReturnsAtMm { get; set; }
    public double TopLengthMm { get; set; }
    public double MarginMm { get; set; }
    public double AngleDeg { get; set; }
    /// <summary>True when the new straight pieces touch none of the obstacles.</summary>
    public bool ObstacleCleared { get; set; }
    /// <summary>What the new straight pieces would touch. The fittings are not part of the trial.</summary>
    public List<ElementInfo> Hits { get; set; } = new();
    /// <summary>The parameters the new elements take from the piece.</summary>
    public List<string> Parameters { get; set; } = new();
    /// <summary>How many new straight pieces are made: four in one piece, three between two pieces in line.</summary>
    public int NewSegments { get; set; } = 4;
    public List<long>? Pieces { get; set; }
    public List<long>? Removed { get; set; }
    public List<long>? Carried { get; set; }
    public List<long>? ByHand { get; set; }
    public List<long>? Lost { get; set; }
    /// <summary>For a buried piece: depth of the raised part below the ground, and the least the saved limits ask for its network.</summary>
    public string? Network { get; set; }
    public double? CoverMm { get; set; }
    public double? CoverRequiredMm { get; set; }
    public bool? CoverOk { get; set; }
    public List<string>? Warnings { get; set; }
    public EditStatus? Edit { get; set; }
    public bool Applied { get; set; }
    /// <summary>The number of the change in the history, when it was made.</summary>
    public int? Record { get; set; }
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

    // Pipes and ducts have no list of their own: the new pieces are copies, the fittings take the workset.
    static IEnumerable<(string Name, string[] Words)> For(string kind) =>
        kind == "conduit" ? Tray.Where(t => !NotForConduits.Contains(t.Name))
        : kind == "cableTray" ? Tray
        : Enumerable.Empty<(string, string[])>();

    /// <summary>The list the studio gave for this kind of piece, if any.</summary>
    static List<string>? Listed(string kind, StudioNames? names) =>
        kind == "cableTray" ? names?.TrayParameters : kind == "conduit" ? names?.ConduitParameters : null;

    /// <summary>The names to keep, the workset first.</summary>
    public static List<string> Names(string kind, StudioNames? names = null) =>
        new[] { "Workset" }.Concat(Listed(kind, names) ?? For(kind).Select(t => t.Name)).ToList();

    /// <summary>The name to keep that this parameter stands for, or null when it is not one to keep.</summary>
    public static string? Find(string kind, string parameterName, StudioNames? names = null)
    {
        string[] words = Words(parameterName);
        if (Listed(kind, names) is List<string> listed)
        {
            // The names the studio gave: the whole name must match, whatever the capitals and the accents.
            string plain = string.Join(' ', words);
            return listed.FirstOrDefault(n => string.Join(' ', Words(n)) == plain);
        }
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
