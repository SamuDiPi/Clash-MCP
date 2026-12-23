namespace ClashMcp.Core;

/// <summary>
/// How the studio calls its own parameters. The program uses these names where it looks for a
/// parameter by name: the base rules on laying, the networks of buried pieces, the fire rating, the
/// parameters a jump copies onto the new fittings. Kept for the user of this computer, for all models.
/// </summary>
public sealed class StudioNames
{
    /// <summary>The parameter that tells one installation or network from another.</summary>
    public string System { get; set; } = "Impianto";
    /// <summary>The parameter that says how a piece is laid: in a chase, flush, buried.</summary>
    public string Laying { get; set; } = "Posa";
    /// <summary>The parameter with the fire rating of walls and slabs. Null: the standard one of the modelling program.</summary>
    public string? FireRating { get; set; }
    /// <summary>The parameters a new piece or fitting takes from a cable tray. Null: the usual list, recognised by the words in the name.</summary>
    public List<string>? TrayParameters { get; set; }
    /// <summary>The same for conduits.</summary>
    public List<string>? ConduitParameters { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }

    /// <summary>The names in use in this program: those last approved on this computer.</summary>
    public static StudioNames Current { get; set; } = new();

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clash-MCP", "nomi-parametri.json");

    public static StudioNames Load(string path)
    {
        try
        {
            if (File.Exists(path)) return global::System.Text.Json.JsonSerializer.Deserialize<StudioNames>(File.ReadAllText(path), Json.Options) ?? new StudioNames();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or global::System.Text.Json.JsonException)
        {
            Log.Write($"nomi dei parametri non letti da {path}: {e.Message}");
        }
        return new StudioNames();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, global::System.Text.Json.JsonSerializer.Serialize(this, Json.Options));
    }

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(System)) errors.Add("system cannot be empty");
        if (string.IsNullOrWhiteSpace(Laying)) errors.Add("laying cannot be empty");
        if (FireRating is not null && FireRating.Trim().Length == 0) errors.Add("fireRating: leave it out for the standard one, or give a name");
        if ((TrayParameters ?? new()).Concat(ConduitParameters ?? new()).Any(string.IsNullOrWhiteSpace)) errors.Add("a parameter name cannot be empty");
        return errors;
    }

    public StudioNames Trimmed() => new()
    {
        System = System.Trim(), Laying = Laying.Trim(), FireRating = FireRating?.Trim(),
        TrayParameters = TrayParameters?.Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        ConduitParameters = ConduitParameters?.Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
    };
}

/// <summary>
/// A value written on a parameter of many elements at once: the ids, or all those of the type of
/// one element, on a level if given.
/// </summary>
public sealed class SetParameterRequest
{
    public List<long> Ids { get; set; } = new();
    public long? SameTypeAs { get; set; }
    public string? Level { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The value as text, as the modelling program shows it: "interrata", "sì", "300 mm".</summary>
    public string Value { get; set; } = "";
}

/// <summary>What the model source found for a change of a parameter, before anything is written.</summary>
public sealed class ParameterPlan
{
    public List<long> ToChange { get; set; } = new();
    public List<long> Already { get; set; } = new();
    /// <summary>Elements without the parameter, those where it is read-only, those where it belongs to the type.</summary>
    public List<long> Missing { get; set; } = new();
    public List<long> ReadOnly { get; set; } = new();
    public List<long> OnType { get; set; } = new();
    /// <summary>"id: value now", a few of those that change.</summary>
    public List<string> Before { get; set; } = new();
    public string Kind { get; set; } = "";
    public List<string> Warnings { get; set; } = new();
}

public sealed class ParameterResult
{
    public List<long> Changed { get; set; } = new();
    /// <summary>"id: reason".</summary>
    public List<string> Failed { get; set; } = new();
    /// <summary>How to undo this change: kept by the register in its history, never sent to the assistant.</summary>
    [global::System.Text.Json.Serialization.JsonIgnore]
    public UndoData? Undo { get; set; }
}

public sealed class ParameterOutcome
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public ParameterPlan Plan { get; set; } = new();
    public EditStatus? Edit { get; set; }
    public bool Applied { get; set; }
    /// <summary>The number of the change in the history, when it was made.</summary>
    public int? Record { get; set; }
    public string? UserDecision { get; set; }
    public ParameterResult? Done { get; set; }
}
