using System.Security.Cryptography;
using System.Text;

namespace ClashMcp.Core;

/// <summary>What the register knows about one model element. Lengths in millimetres.</summary>
public sealed class ElementInfo
{
    public long Id { get; set; }
    public string UniqueId { get; set; } = "";
    public string? IfcGuid { get; set; }
    /// <summary>Empty for the host model, otherwise the name of the linked model.</summary>
    public string Document { get; set; } = "";
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Level { get; set; }
    public string? System { get; set; }
    /// <summary>Diameter, or the largest side of the cross-section.</summary>
    public double? SizeMm { get; set; }
    public Dictionary<string, string> Params { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Stable identity of the element inside the project.</summary>
    public string Ref() => Document + "|" + (UniqueId.Length > 0 ? UniqueId : Id.ToString());

    public string Label() => $"{Category} {Name} [{Id}]".Replace("  ", " ");
}

public sealed record ElementRef(string Document, long Id);

/// <summary>One intersection as the geometry engine reports it, before the register sees it.</summary>
public sealed class RawClash
{
    public ElementInfo A { get; set; } = new();
    public ElementInfo B { get; set; } = new();
    public double VolumeCm3 { get; set; }
    /// <summary>Centre of the overlap, metres.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    /// <summary>False when the exact check failed and only the bounding boxes overlap.</summary>
    public bool Verified { get; set; } = true;
}

public enum ClashStatus { New, Active, Resolved, Approved }

public enum Severity { Unclassified, Negligible, Minor, Major, Critical }

public sealed class Clash
{
    public string Key { get; set; } = "";
    public string Test { get; set; } = "";
    public ElementInfo A { get; set; } = new();
    public ElementInfo B { get; set; } = new();
    public double VolumeCm3 { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public bool Verified { get; set; } = true;
    public ClashStatus Status { get; set; }
    public Severity Severity { get; set; }
    /// <summary>The approved rule that set the severity, if any.</summary>
    public string? RuleId { get; set; }
    /// <summary>Ref of the element this clash is grouped under.</summary>
    public string Group { get; set; } = "";
    public string? Note { get; set; }
    public string? Assignee { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public DateTime? ResolvedAt { get; set; }

    public string? Level() => A.Level ?? B.Level;

    public static string MakeKey(string test, ElementInfo a, ElementInfo b)
    {
        string ra = a.Ref(), rb = b.Ref();
        if (string.CompareOrdinal(ra, rb) > 0) (ra, rb) = (rb, ra);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(test + "\n" + ra + "\n" + rb));
        return Convert.ToHexString(hash, 0, 5).ToLowerInvariant();
    }
}

/// <summary>A saved interference test: two sets of categories, an optional level, a tolerance.</summary>
public sealed class TestDefinition
{
    public string Name { get; set; } = "";
    public List<string> CategoriesA { get; set; } = new();
    public List<string> CategoriesB { get; set; } = new();
    public string? Level { get; set; }
    /// <summary>Overlaps smaller than this are dropped as contact noise.</summary>
    public double MinVolumeCm3 { get; set; } = 1.0;
    public bool IncludeLinks { get; set; } = true;
    public DateTime? LastRun { get; set; }
}

public enum RuleState { Proposed, Approved, Rejected }

public sealed class Condition
{
    /// <summary>"a", "b" or "any". Ignored for fields of the clash itself.</summary>
    public string Side { get; set; } = "any";
    public string Field { get; set; } = "";
    public string Op { get; set; } = "eq";
    public string? Value { get; set; }
}

/// <summary>
/// A classification rule. Anyone can propose one, with a reason; only an approved rule
/// is applied, and it is applied by the engine, not by a model.
/// </summary>
public sealed class Rule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Reason { get; set; } = "";
    public Severity Severity { get; set; }
    public List<Condition> Conditions { get; set; } = new();
    /// <summary>Limits the rule to one test; null applies it to all.</summary>
    public string? Test { get; set; }
    public RuleState State { get; set; }
    public string ProposedBy { get; set; } = "";
    public string? DecidedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
}

public sealed class RunRecord
{
    public string Test { get; set; } = "";
    public DateTime At { get; set; }
    public int Found { get; set; }
    public int New { get; set; }
    public int Reopened { get; set; }
    public int Resolved { get; set; }
}

/// <summary>Everything the register keeps for one model. Saved as one JSON file.</summary>
public sealed class ProjectData
{
    public int Version { get; set; } = 1;
    public int NextRuleNumber { get; set; } = 1;
    public List<TestDefinition> Tests { get; set; } = new();
    public List<Rule> Rules { get; set; } = new();
    public List<Clash> Clashes { get; set; } = new();
    public List<RunRecord> Runs { get; set; } = new();
}

public sealed class ModelInfo
{
    public string Title { get; set; } = "";
    /// <summary>Where the register of this model is kept.</summary>
    public string StorePath { get; set; } = "";
}

public sealed class ModelSummary
{
    public string Title { get; set; } = "";
    public List<string> Levels { get; set; } = new();
    public List<string> Links { get; set; } = new();
    /// <summary>Category name and number of elements, host and links together.</summary>
    public Dictionary<string, int> Categories { get; set; } = new();
}
