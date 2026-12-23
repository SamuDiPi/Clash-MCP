using System.Globalization;

namespace ClashMcp.Core;

/// <summary>Applies approved rules to clashes. Pure and deterministic.</summary>
public static class RuleEngine
{
    public static readonly string[] ElementFields = { "category", "categoryCode", "name", "level", "system", "workset", "sizeMm", "document", "part", "fireRating" };
    public static readonly string[] ClashFields = { "volumeCm3", "verified", "clashLevel", "relation", "finding" };
    public static readonly string[] Ops = { "eq", "neq", "contains", "in", "lt", "lte", "gt", "gte", "exists", "missing" };
    public const string ParamPrefix = "param:";

    /// <summary>Returns the problems of a rule definition; empty when it is valid.</summary>
    public static List<string> Validate(Rule rule)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(rule.Name)) errors.Add("name is required");
        if (string.IsNullOrWhiteSpace(rule.Reason)) errors.Add("reason is required: a rule without a stated reason cannot be reviewed");
        if (rule.Severity == Severity.Unclassified) errors.Add("severity must be Negligible, Minor, Major or Critical");
        if (rule.Conditions.Count == 0) errors.Add("at least one condition is required");
        foreach (Condition c in rule.Conditions)
        {
            bool clashField = ClashFields.Contains(c.Field);
            bool elementField = ElementFields.Contains(c.Field) ||
                (c.Field.StartsWith(ParamPrefix, StringComparison.Ordinal) && c.Field.Length > ParamPrefix.Length);
            if (!clashField && !elementField)
                errors.Add($"unknown field '{c.Field}' (use {string.Join(", ", ElementFields)}, {string.Join(", ", ClashFields)} or param:<name>)");
            if (!Ops.Contains(c.Op)) errors.Add($"unknown op '{c.Op}' (use {string.Join(", ", Ops)})");
            if (c.Side is not ("a" or "b" or "any")) errors.Add($"side must be a, b or any, not '{c.Side}'");
            if (c.Op is not ("exists" or "missing") && c.Value is null) errors.Add($"condition on '{c.Field}' needs a value");
            if (c.Op is "lt" or "lte" or "gt" or "gte" && !TryNumber(c.Value, out _))
                errors.Add($"condition on '{c.Field}' compares numbers but '{c.Value}' is not one");
        }
        return errors;
    }

    /// <summary>
    /// True when the clash satisfies every condition. Conditions on side a and b must hold
    /// together for one of the two ways of pairing the sides with the elements, so a rule
    /// does not depend on which element the engine happened to report first.
    /// </summary>
    public static bool Matches(Rule rule, Clash clash)
    {
        if (rule.Test is not null && !string.Equals(rule.Test, clash.Test, StringComparison.OrdinalIgnoreCase)) return false;
        return MatchesAs(rule, clash, clash.A, clash.B) || MatchesAs(rule, clash, clash.B, clash.A);
    }

    static bool MatchesAs(Rule rule, Clash clash, ElementInfo a, ElementInfo b)
    {
        foreach (Condition c in rule.Conditions)
        {
            bool ok;
            if (ClashFields.Contains(c.Field)) ok = Test(c, ClashValue(clash, c.Field));
            else if (c.Side == "a") ok = Test(c, ElementValue(a, c.Field));
            else if (c.Side == "b") ok = Test(c, ElementValue(b, c.Field));
            else ok = Test(c, ElementValue(a, c.Field)) || Test(c, ElementValue(b, c.Field));
            if (!ok) return false;
        }
        return true;
    }

    static string? ClashValue(Clash clash, string field) => field switch
    {
        "volumeCm3" => clash.VolumeCm3.ToString(CultureInfo.InvariantCulture),
        "verified" => clash.Verified ? "true" : "false",
        "clashLevel" => clash.Level(),
        "relation" => clash.Relation,
        "finding" => clash.Finding?.Kind,
        _ => null,
    };

    static string? ElementValue(ElementInfo e, string field)
    {
        if (field.StartsWith(ParamPrefix, StringComparison.Ordinal))
            return e.Params.TryGetValue(field[ParamPrefix.Length..], out string? v) && v.Length > 0 ? v : null;
        return field switch
        {
            "category" => Blank(e.Category),
            "categoryCode" => Blank(e.CategoryCode),
            "name" => Blank(e.Name),
            "level" => Blank(e.Level),
            "system" => Blank(e.System),
            "workset" => Blank(e.Workset),
            "document" => e.Document,
            "part" => Blank(e.Part),
            "fireRating" => Blank(e.FireRating),
            "sizeMm" => e.SizeMm?.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    static string? Blank(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>Missing data never satisfies a condition, except the explicit "missing".</summary>
    static bool Test(Condition c, string? actual)
    {
        if (c.Op == "missing") return actual is null;
        if (actual is null) return false;
        if (c.Op == "exists") return true;
        string expected = c.Value ?? "";
        switch (c.Op)
        {
            case "eq": return Same(actual, expected);
            case "neq": return !Same(actual, expected);
            case "contains": return actual.Contains(expected, StringComparison.OrdinalIgnoreCase);
            case "in": return expected.Split(';').Any(part => Same(actual, part.Trim()));
        }
        if (!TryNumber(actual, out double x) || !TryNumber(expected, out double y)) return false;
        return c.Op switch
        {
            "lt" => x < y,
            "lte" => x <= y,
            "gt" => x > y,
            "gte" => x >= y,
            _ => false,
        };
    }

    static bool Same(string a, string b)
    {
        if (TryNumber(a, out double x) && TryNumber(b, out double y)) return Math.Abs(x - y) < 1e-9;
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    static bool TryNumber(string? s, out double value)
    {
        value = 0;
        return s is not null && double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Sets severity and rule of a clash from the approved rules. When several match, the most
    /// severe wins, so a broad "negligible" rule can never hide what a narrower rule calls critical.
    /// </summary>
    public static void Classify(Clash clash, IEnumerable<Rule> rules)
    {
        Rule? winner = Winner(clash, rules.Where(r => r.State == RuleState.Approved));
        clash.Severity = winner?.Severity ?? Severity.Unclassified;
        clash.RuleId = winner?.Id;
    }

    public static Rule? Winner(Clash clash, IEnumerable<Rule> rules)
    {
        Rule? winner = null;
        foreach (Rule rule in rules)
            if (Matches(rule, clash) && (winner is null || rule.Severity > winner.Severity))
                winner = rule;
        return winner;
    }
}

/// <summary>What a rule would do to the register if it were approved now.</summary>
public sealed class RulePreview
{
    public int Matches { get; set; }
    /// <summary>Matching clashes whose severity would become the one of this rule.</summary>
    public int WouldChange { get; set; }
    /// <summary>Matching clashes that keep a more severe classification from another rule.</summary>
    public int Overridden { get; set; }
    public Dictionary<string, int> CurrentSeverity { get; set; } = new();
    public List<string> SampleKeys { get; set; } = new();
}
