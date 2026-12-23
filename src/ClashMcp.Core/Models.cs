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
    /// <summary>
    /// The name of the category that does not change with the language of the program,
    /// like OST_PipeCurves. Rules written on it work on any installation.
    /// </summary>
    public string? CategoryCode { get; set; }
    public string Name { get; set; } = "";
    public string? Level { get; set; }
    public string? System { get; set; }
    /// <summary>The workset the element is in, in a workshared model. Studios usually keep one per discipline.</summary>
    public string? Workset { get; set; }
    /// <summary>Diameter, or the largest side of the cross-section.</summary>
    public double? SizeMm { get; set; }
    /// <summary>The two sides of a rectangular cross-section. Null for a round one.</summary>
    public double? WidthMm { get; set; }
    public double? HeightMm { get; set; }
    /// <summary>The fire rating written on the element or on its type, as text. Null when there is none.</summary>
    public string? FireRating { get; set; }
    /// <summary>
    /// The part of the element that takes part in the clash: "param:name" when the solid is
    /// switched by a yes/no parameter, otherwise its subcategory, null for the body of the
    /// element. Tells a detector from its coverage volume.
    /// </summary>
    public string? Part { get; set; }
    public Dictionary<string, string> Params { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Stable identity of the element inside the project.</summary>
    public string Ref() => Document + "|" + (UniqueId.Length > 0 ? UniqueId : Id.ToString());

    /// <summary>Identity by element id, for when the unique id is no longer known (a deleted element).</summary>
    public string IdRef() => Document + "#" + Id;

    public string Label() => $"{Category} {Name} [{Id}]".Replace("  ", " ");
}

public sealed record ElementRef(string Document, long Id);

/// <summary>
/// The elements that move together, and why each is there. Everything in it moves by the same
/// distance, as one rigid body, so that nothing in it bends, changes slope or leaves what it is fixed to.
/// </summary>
public sealed class MoveSet
{
    /// <summary>The elements the move was asked for.</summary>
    public List<long> Named { get; set; } = new();
    /// <summary>Joined to them through connectors: pipes, ducts, trays, conduits, fittings, junctions.</summary>
    public List<long> Connected { get; set; } = new();
    /// <summary>Fixed on an element that moves, like a junction box on a cable tray.</summary>
    public List<long> Hosted { get; set; } = new();
    /// <summary>Not fixed nor joined, but sitting on an element that moves.</summary>
    public List<long> Nearby { get; set; } = new();
    /// <summary>
    /// Elements that stay where they are although something that moves is joined to them, and that
    /// cannot take up the move by getting longer or shorter: there the joint is pulled or comes apart.
    /// </summary>
    public List<long> Strained { get; set; } = new();
    /// <summary>
    /// Straight pieces that stay where they are and take up the move by getting longer or shorter,
    /// because they run in the direction of the move. Their slope does not change.
    /// </summary>
    public List<long> Stretched { get; set; } = new();

    public List<long> All() => Named.Concat(Connected).Concat(Hosted).Concat(Nearby).Distinct().ToList();
}

/// <summary>An element that another person holds in the central model.</summary>
public sealed record HeldElement(long Id, string By);

/// <summary>
/// Whether some elements can be changed now. In a workshared model changing an element borrows it
/// from the central model in the name of the person who changes it, until they synchronise.
/// </summary>
public sealed class EditStatus
{
    /// <summary>True when the model is workshared. When false nothing else matters.</summary>
    public bool Shared { get; set; }
    /// <summary>The worksets the elements are in.</summary>
    public List<string> Worksets { get; set; } = new();
    /// <summary>The elements another person holds, directly or through their workset.</summary>
    public List<HeldElement> Held { get; set; } = new();
    /// <summary>The elements of which the central model has a newer version, or which it no longer has.</summary>
    public List<long> OutOfDate { get; set; } = new();
    /// <summary>True when the person at the model already holds every element: changing them borrows nothing new.</summary>
    public bool AllBorrowedByMe { get; set; }

    /// <summary>Why the elements cannot be changed now, or null when they can.</summary>
    public string? Blocked()
    {
        if (!Shared) return null;
        if (Held.Count > 0)
            return "Held by other people in the central model: " +
                   string.Join(", ", Held.Take(8).Select(h => $"element {h.Id} by {h.By}")) + (Held.Count > 8 ? $" and {Held.Count - 8} more" : "") +
                   ". They cannot be changed until those people synchronise and release them. Tell the user who holds what; nothing was asked to them.";
        if (OutOfDate.Count > 0)
            return $"The central model has a newer version of {(OutOfDate.Count == 1 ? "element " + OutOfDate[0] : OutOfDate.Count + " of these elements")}: the user must synchronise with central before the change.";
        return null;
    }
}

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
    /// <summary>
    /// Set when the two elements overlap by construction: "connected" (a pipe and its fitting)
    /// or "hosted" (a device and the ceiling it is mounted in). Left out unless the test asks for them.
    /// </summary>
    public string? Relation { get; set; }
    /// <summary>Set when this is not an overlap but a measure out of its limit, like a buried pipe too shallow.</summary>
    public FindingInfo? Finding { get; set; }
}

/// <summary>A measure out of its limit: what was measured and what was asked.</summary>
public sealed class FindingInfo
{
    /// <summary>crossing, parallel, cover, slope, pull, bends.</summary>
    public string Kind { get; set; } = "";
    public double Measured { get; set; }
    public double Required { get; set; }
    public string Unit { get; set; } = "mm";
    public double? LengthM { get; set; }

    public string Text() => $"{Kind}: {Measured:0.##} {Unit} (limit {Required:0.##} {Unit})" + (LengthM is double m ? $", for {m:0.##} m" : "");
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
    public string? Relation { get; set; }
    /// <summary>Set when this is not an overlap but a measure out of its limit.</summary>
    public FindingInfo? Finding { get; set; }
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
    /// <summary>When a resolved clash was last found again.</summary>
    public DateTime? ReopenedAt { get; set; }
    /// <summary>When the clash was accepted as it is.</summary>
    public DateTime? ApprovedAt { get; set; }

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
    /// <summary>
    /// "hard": the solids of A against the solids of B. "clearance": the free space that must
    /// stay in front of each element of A (a panel that has to be opened) against the solids of B.
    /// </summary>
    public string Kind { get; set; } = "hard";
    /// <summary>For a clearance test: depth of the free space in front of the element.</summary>
    public double? ClearanceMm { get; set; }
    /// <summary>
    /// For a clearance test: on which sides of the element the free space must stay. Null: front only.
    /// front, back, sides (left and right of who looks at the front), above, below.
    /// </summary>
    public List<string>? ClearanceFaces { get; set; }
    /// <summary>Also record elements that overlap by construction (connected or hosted).</summary>
    public bool IncludeRelated { get; set; }
    /// <summary>
    /// Which elements exist for the test. Null: what the views of the project show, so that an element
    /// demolished earlier or built in a later phase is not checked. "*": every element, whatever its
    /// phase. Otherwise the name of a phase.
    /// </summary>
    public string? Phase { get; set; }
    /// <summary>Name of the phase filter. Null: the one the views use.</summary>
    public string? PhaseFilter { get; set; }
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

/// <summary>
/// Geometry that is drawn in a family but is not a physical object: the coverage radius of a
/// detector, the light cone of a fixture, a maintenance zone. An approved exclusion keeps the
/// solids of that subcategory out of the search, while the body of the element is still checked.
/// </summary>
public sealed class GeometryExclusion
{
    public string Id { get; set; } = "";
    /// <summary>Category of the elements; null applies to every category.</summary>
    public string? Category { get; set; }
    /// <summary>The solids of this subcategory are left out. Empty when the exclusion is by parameter.</summary>
    public string Subcategory { get; set; } = "";
    /// <summary>
    /// Or: the solids switched on and off by this yes/no parameter of the family are left out,
    /// whatever its value in the model. This is how coverage volumes are usually built.
    /// </summary>
    public string? Parameter { get; set; }
    public string Reason { get; set; } = "";
    public RuleState State { get; set; }
    public string ProposedBy { get; set; } = "";
    public string? DecidedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? DecidedAt { get; set; }

    /// <summary>The name a clash carries in ElementInfo.Part when it is on this geometry.</summary>
    public string PartName() => GeometryPart.NameOf(Subcategory, Parameter);

    public bool Covers(string category, string? part) =>
        part is not null && string.Equals(part, PartName(), StringComparison.OrdinalIgnoreCase) &&
        (Category is null || string.Equals(Category, category, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One subcategory of solids found in the elements of a category.</summary>
public sealed class GeometryPart
{
    public string Category { get; set; } = "";
    /// <summary>Empty for the body of the elements.</summary>
    public string Subcategory { get; set; } = "";
    /// <summary>The yes/no family parameter that shows and hides these solids, if there is one.</summary>
    public string? Parameter { get; set; }
    /// <summary>Elements in which the parameter is on now, so the solids are present in the model.</summary>
    public int? SwitchedOn { get; set; }
    public int Elements { get; set; }
    public int Solids { get; set; }
    /// <summary>Average volume of this part in one element.</summary>
    public double AverageVolumeCm3 { get; set; }
    /// <summary>Never checked, whatever the exclusions say: light sources, which are not objects.</summary>
    public bool AlwaysExcluded { get; set; }
    /// <summary>Id of the approved or proposed exclusion that names this part, filled by the register.</summary>
    public string? Exclusion { get; set; }
    public string? ExclusionState { get; set; }

    /// <summary>Empty for the body; "param:name" for parameter-driven solids, which wins over the subcategory.</summary>
    public string PartName() => NameOf(Subcategory, Parameter);

    public static string NameOf(string subcategory, string? parameter) =>
        string.IsNullOrEmpty(parameter) ? subcategory : RuleEngine.ParamPrefix + parameter;
}

public sealed class RunRecord
{
    public string Test { get; set; } = "";
    public DateTime At { get; set; }
    public int Found { get; set; }
    public int New { get; set; }
    public int Reopened { get; set; }
    public int Resolved { get; set; }
    /// <summary>Open clashes of the test after this run, accepted ones not counted. Null in records written before this was kept.</summary>
    public int? Open { get; set; }
    public Dictionary<string, int>? OpenBySeverity { get; set; }
    /// <summary>True when only the changed elements were checked again.</summary>
    public bool Partial { get; set; }
}

/// <summary>A picture of the view that shows some elements.</summary>
public sealed record ViewImage(string MimeType, byte[] Data);

public enum ImageKind { None, Jpeg, Png }

/// <summary>Everything the register keeps for one model. Saved as one JSON file.</summary>
public sealed class ProjectData
{
    public int Version { get; set; } = 1;
    public int NextRuleNumber { get; set; } = 1;
    public int NextExclusionNumber { get; set; } = 1;
    public List<GeometryExclusion> Exclusions { get; set; } = new();
    public List<TestDefinition> Tests { get; set; } = new();
    public List<Rule> Rules { get; set; } = new();
    public List<Clash> Clashes { get; set; } = new();
    public List<RunRecord> Runs { get; set; } = new();
    /// <summary>The limits for buried networks, as the person at the model approved them.</summary>
    public BuriedSettings? Buried { get; set; }
    /// <summary>The colours put in the view of the register, renewed after each run; null when there are none.</summary>
    public ViewColoring? Colors { get; set; }
    /// <summary>The changes made to the model through the register, the oldest first.</summary>
    public List<ChangeRecord> History { get; set; } = new();
    public int NextChangeNumber { get; set; } = 1;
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
    /// <summary>Category name and its language-independent code.</summary>
    public Dictionary<string, string> CategoryCodes { get; set; } = new();
}

/// <summary>The identifier other programs use to find an element exchanged through IFC and BCF.</summary>
public static class IfcGuid
{
    const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";

    /// <summary>The 22-character IFC form of a GUID.</summary>
    public static string FromGuid(Guid guid)
    {
        byte[] b = guid.ToByteArray();
        uint data1 = BitConverter.ToUInt32(b, 0);
        uint data2 = BitConverter.ToUInt16(b, 4), data3 = BitConverter.ToUInt16(b, 6);
        uint[] parts =
        {
            data1 >> 24,
            data1 & 0xFFFFFF,
            (data2 << 8) | (data3 >> 8),
            ((data3 & 0xFF) << 16) | ((uint)b[8] << 8) | b[9],
            ((uint)b[10] << 16) | ((uint)b[11] << 8) | b[12],
            ((uint)b[13] << 16) | ((uint)b[14] << 8) | b[15],
        };
        var text = new char[22];
        int at = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            int length = i == 0 ? 2 : 4;
            for (int k = length - 1; k >= 0; k--)
            {
                text[at + k] = Digits[(int)(parts[i] % 64)];
                parts[i] /= 64;
            }
            at += length;
        }
        return new string(text);
    }
}
