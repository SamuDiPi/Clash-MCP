namespace ClashMcp.Core;

/// <summary>An element of the host model and the colour to give it in the view of the register.</summary>
public sealed record ElementColor(ElementRef Element, byte R, byte G, byte B);

/// <summary>What colouring the view of the register did.</summary>
public sealed class ColorResult
{
    public string View { get; set; } = "";
    public int Colored { get; set; }
    /// <summary>Elements of linked models: the modelling program does not let a view colour them one by one.</summary>
    public int Linked { get; set; }
    /// <summary>Elements that are no longer in the model.</summary>
    public int Missing { get; set; }
    /// <summary>Elements coloured before that went back to their normal look.</summary>
    public int Cleared { get; set; }
}

/// <summary>What the register remembers of the colours it put in the view, to put them again after each run and to take them away.</summary>
public sealed class ViewColoring
{
    /// <summary>severity or status.</summary>
    public string By { get; set; } = "severity";
    /// <summary>Only the clashes of this test, or all when null.</summary>
    public string? Test { get; set; }
    public List<ElementRef> Elements { get; set; } = new();
    public DateTime At { get; set; }
}

/// <summary>A 3D view saved in the model for one group, with the elements it frames.</summary>
public sealed class GroupView
{
    public string Name { get; set; } = "";
    public List<ElementRef> Elements { get; set; } = new();
}

/// <summary>What saving the views of the groups did, view by view.</summary>
public sealed class GroupViewResult
{
    public string Name { get; set; } = "";
    /// <summary>created, updated or missing (none of its elements is in the model any more).</summary>
    public string Outcome { get; set; } = "";
}

/// <summary>The colours of the register: strong ones for the model, light ones behind the rows of a report.</summary>
public static class Palette
{
    public static (byte R, byte G, byte B) Of(Severity s) => s switch
    {
        Severity.Critical => (220, 30, 30),
        Severity.Major => (245, 140, 0),
        Severity.Minor => (235, 205, 0),
        Severity.Negligible => (160, 160, 160),
        _ => (150, 70, 200),
    };

    public static (byte R, byte G, byte B) Of(ClashStatus s) => s switch
    {
        ClashStatus.New => (220, 30, 30),
        ClashStatus.Active => (245, 140, 0),
        ClashStatus.Approved => (40, 160, 60),
        _ => (160, 160, 160),
    };

    public static (byte R, byte G, byte B)? Light(Severity s) => s switch
    {
        Severity.Critical => (246, 201, 201),
        Severity.Major => (253, 226, 192),
        Severity.Minor => (255, 246, 196),
        _ => null,
    };

    public static string Name(Severity s) => s switch
    {
        Severity.Critical => "rosso",
        Severity.Major => "arancione",
        Severity.Minor => "giallo",
        Severity.Negligible => "grigio",
        _ => "viola",
    };

    public static string Name(ClashStatus s) => s switch
    {
        ClashStatus.New => "rosso",
        ClashStatus.Active => "arancione",
        ClashStatus.Approved => "verde",
        _ => "grigio",
    };

    public static string StatusName(ClashStatus s) => s switch
    {
        ClashStatus.New => "Nuova",
        ClashStatus.Active => "Attiva",
        ClashStatus.Approved => "Accettata",
        _ => "Risolta",
    };

    /// <summary>
    /// The name of the saved view of a group: the modelling program refuses some characters in
    /// the names of views, and a name too long is hard to read in the list of views.
    /// </summary>
    public static string ViewName(string label)
    {
        var name = new System.Text.StringBuilder("Clash-MCP - ");
        foreach (char ch in label)
            name.Append(ch switch { '[' or '{' or '<' => '(', ']' or '}' or '>' => ')', '|' or ';' or ':' or '\\' or '?' or '`' or '~' => '-', _ => ch });
        string s = string.Join(' ', name.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= 120 ? s : s[..120].TrimEnd();
    }
}
