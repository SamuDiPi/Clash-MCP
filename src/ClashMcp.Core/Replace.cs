namespace ClashMcp.Core;

/// <summary>A type loaded in the open model: what an element can be changed into.</summary>
public sealed class TypeInfo
{
    public long Id { get; set; }
    public string Category { get; set; } = "";
    public string CategoryCode { get; set; } = "";
    public string Family { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>How many elements of the open model have this type.</summary>
    public int Count { get; set; }

    public string Label() => Family.Length == 0 ? Name : $"{Family} : {Name}";
}

/// <summary>
/// A change of type or of size. The elements are the ids given, or all those of the type of one
/// element (sameTypeAs), on one level if given. All of one category: a type never crosses categories.
/// </summary>
public sealed class ReplaceRequest
{
    public List<long> Ids { get; set; } = new();
    public long? SameTypeAs { get; set; }
    public string? Level { get; set; }
    /// <summary>The new type, from list_types. Null to change only the size.</summary>
    public long? TypeId { get; set; }
    /// <summary>New size of straight pieces: width and height for trays and rectangular ducts, diameter for the round ones.</summary>
    public double? WidthMm { get; set; }
    public double? HeightMm { get; set; }
    public double? DiameterMm { get; set; }

    public bool ChangesSize => WidthMm is not null || HeightMm is not null || DiameterMm is not null;
}

/// <summary>What the model source worked out for a change, before anything is changed.</summary>
public sealed class ReplacePlan
{
    public List<long> Elements { get; set; } = new();
    public string Category { get; set; } = "";
    /// <summary>The types the elements have now, with how many of each.</summary>
    public Dictionary<string, int> FromTypes { get; set; } = new();
    public TypeInfo? ToType { get; set; }
    /// <summary>True when the new type is of another category: each element is deleted and a new one placed where it was.</summary>
    public bool NewFamily { get; set; }
    /// <summary>Elements that were joined to the old ones and could not be joined to the new ones: to join by hand.</summary>
    public List<long> Reconnect { get; set; } = new();
    /// <summary>Fittings joined to the straight pieces: their size follows the new one.</summary>
    public List<long> Fittings { get; set; } = new();
    /// <summary>Existing elements the change touches: the elements and the fittings.</summary>
    public List<long> Touched { get; set; } = new();
    /// <summary>True when the change was really tried in the model and undone: then clashes, parameters and joints were measured.</summary>
    public bool Tried { get; set; }
    public List<RawClash> Clashes { get; set; } = new();
    /// <summary>"name → id": parameters with a value that the new type does not have, so the value goes.</summary>
    public List<string> Lost { get; set; } = new();
    /// <summary>Elements that were joined to something and would no longer be.</summary>
    public List<long> Disconnected { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

/// <summary>What was changed.</summary>
public sealed class ReplaceResult
{
    public List<long> Changed { get; set; } = new();
    /// <summary>"id: reason" for each element the modelling program did not let change.</summary>
    public List<string> Failed { get; set; } = new();
    /// <summary>Parameters written back with the value they had before the change.</summary>
    public List<string> Restored { get; set; } = new();
    public List<string> Lost { get; set; } = new();
    public List<long> Disconnected { get; set; } = new();
    /// <summary>With another category: "old id → new id" for each element placed again.</summary>
    public List<string> NewIds { get; set; } = new();
    public List<long> Reconnect { get; set; } = new();
    /// <summary>How to undo this change: kept by the register in its history, never sent to the assistant.</summary>
    [global::System.Text.Json.Serialization.JsonIgnore]
    public UndoData? Undo { get; set; }
}

/// <summary>What a change of type or size would do, and what it did when it was applied.</summary>
public sealed class ReplaceOutcome
{
    public int Count { get; set; }
    public List<long> Elements { get; set; } = new();
    public string Category { get; set; } = "";
    public Dictionary<string, int> FromTypes { get; set; } = new();
    public TypeInfo? ToType { get; set; }
    public bool NewFamily { get; set; }
    public List<long>? Reconnect { get; set; }
    public double? WidthMm { get; set; }
    public double? HeightMm { get; set; }
    public double? DiameterMm { get; set; }
    public List<long>? Fittings { get; set; }
    public bool Tried { get; set; }
    /// <summary>Keys of the open clashes of these elements that would disappear, and the clashes that would appear.</summary>
    public List<string> Resolved { get; set; } = new();
    public List<RawClash> Created { get; set; } = new();
    public int Remaining { get; set; }
    public List<string>? Lost { get; set; }
    public List<long>? Disconnected { get; set; }
    public List<string>? Warnings { get; set; }
    public EditStatus? Edit { get; set; }
    public bool Applied { get; set; }
    /// <summary>The number of the change in the history, when it was made.</summary>
    public int? Record { get; set; }
    public string? UserDecision { get; set; }
    public ReplaceResult? Built { get; set; }
}
