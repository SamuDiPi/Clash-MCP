namespace ClashMcp.Core;

/// <summary>One end of an opening: what is crossed, or what crosses it.</summary>
public sealed class OpeningElement
{
    public long Id { get; set; }
    public string Document { get; set; } = "";
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Level { get; set; }
    public string? System { get; set; }
    /// <summary>The fire rating of the element crossed: where there is one, the crossing has to be sealed.</summary>
    public string? FireRating { get; set; }
}

/// <summary>A hole to ask for: where an installation goes through a beam, a slab or a wall.</summary>
public sealed class Opening
{
    /// <summary>Key of the clash it comes from.</summary>
    public string Key { get; set; } = "";
    public string Test { get; set; } = "";
    public OpeningElement Through { get; set; } = new();
    /// <summary>round, rectangular, or unknown when the register has only the largest side.</summary>
    public string Shape { get; set; } = "unknown";
    /// <summary>Outside size of what goes through: diameter, or the largest side.</summary>
    public double? SizeMm { get; set; }
    public double? WidthMm { get; set; }
    public double? HeightMm { get; set; }
    /// <summary>Size of the hole: the size above plus the margin on each side. Null when no margin was given.</summary>
    public double? OpeningMm { get; set; }
    public double? OpeningWidthMm { get; set; }
    public double? OpeningHeightMm { get; set; }
    /// <summary>Centre of the crossing, metres.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    public Severity Severity { get; set; }
    public ClashStatus Status { get; set; }
    public string? Assignee { get; set; }
    /// <summary>Number of the slot of its group it would be merged into. Null when it stays a hole of its own.</summary>
    public int? Slot { get; set; }
}

/// <summary>
/// Holes of one element close enough to become one slot. Its sizes are an estimate from the centres and
/// the sizes of the installations: to be checked on the drawing.
/// </summary>
public sealed class OpeningSlot
{
    public int Number { get; set; }
    public int Count { get; set; }
    public List<string> Keys { get; set; } = new();
    /// <summary>The longer side.</summary>
    public double LengthMm { get; set; }
    /// <summary>The other side: the height in a wall or a beam, the width in a slab.</summary>
    public double WidthMm { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
}

/// <summary>The openings in one beam, column, slab or wall.</summary>
public sealed class OpeningGroup
{
    /// <summary>structure, floor, wall or roof.</summary>
    public string HostKind { get; set; } = "";
    public OpeningElement Host { get; set; } = new();
    public int Count { get; set; }
    public List<Opening> Openings { get; set; } = new();
    public List<OpeningSlot>? Slots { get; set; }
}

public sealed class OpeningList
{
    public int Total { get; set; }
    public int Hosts { get; set; }
    public Dictionary<string, int> ByHostKind { get; set; } = new();
    public double? MarginMm { get; set; }
    public double? MergeWithinMm { get; set; }
    /// <summary>Crossings of elements with a fire rating: each has to be sealed.</summary>
    public int Sealings { get; set; }
    public int Slots { get; set; }
    public List<OpeningGroup> Groups { get; set; } = new();
    public List<string> Notes { get; set; } = new();
}

/// <summary>
/// Reads the register as a request for openings: every open clash between a line of an installation
/// and a structural element, a slab or a wall is a hole someone has to agree to. Pure.
/// </summary>
public static class Openings
{
    static readonly HashSet<string> Lines = new(StringComparer.OrdinalIgnoreCase)
    {
        "OST_DuctCurves", "OST_DuctFitting", "OST_DuctAccessory", "OST_PipeCurves", "OST_PipeFitting", "OST_PipeAccessory",
        "OST_CableTray", "OST_CableTrayFitting", "OST_Conduit", "OST_ConduitFitting", "OST_FlexDuctCurves", "OST_FlexPipeCurves",
    };

    static string? HostKind(string? code) => code switch
    {
        "OST_StructuralFraming" or "OST_StructuralColumns" or "OST_StructuralFoundation" => "structure",
        "OST_Floors" => "floor",
        "OST_Walls" => "wall",
        "OST_Roofs" => "roof",
        _ => null,
    };

    static OpeningElement Of(ElementInfo e) => new()
    {
        Id = e.Id, Document = e.Document, Category = e.Category, Name = e.Name, Level = e.Level, System = e.System, FireRating = e.FireRating,
    };

    /// <summary>Holes whose centres are within the given distance of each other, one after the other, become one slot.</summary>
    static void Merge(OpeningGroup group, double withinMm, double? marginMm)
    {
        List<Opening> all = group.Openings;
        int[] set = Enumerable.Range(0, all.Count).ToArray();
        int Root(int i) { while (set[i] != i) i = set[i] = set[set[i]]; return i; }
        static double Apart(Opening a, Opening b) =>
            Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z)) * 1000;
        for (int i = 0; i < all.Count; i++)
            for (int j = i + 1; j < all.Count; j++)
                if (Apart(all[i], all[j]) <= withinMm) set[Root(i)] = Root(j);

        var slots = new List<OpeningSlot>();
        foreach (IGrouping<int, int> g in Enumerable.Range(0, all.Count).GroupBy(Root).Where(g => g.Count() > 1))
        {
            List<Opening> holes = g.Select(i => all[i]).ToList();
            double wide = holes.Max(o => o.WidthMm ?? o.SizeMm ?? 0), tall = holes.Max(o => o.HeightMm ?? o.SizeMm ?? 0), room = 2 * (marginMm ?? 0);
            double dx = (holes.Max(o => o.X) - holes.Min(o => o.X)) * 1000, dy = (holes.Max(o => o.Y) - holes.Min(o => o.Y)) * 1000,
                   dz = (holes.Max(o => o.Z) - holes.Min(o => o.Z)) * 1000;
            double one, two;
            if (group.HostKind is "floor" or "roof")
            {
                // Seen from above: the two sides of the slot lie in the slab.
                double side = Math.Max(wide, tall);
                one = dx + side + room;
                two = dy + side + room;
            }
            else
            {
                // Seen from the front: along the wall or the beam, and in height.
                double along = 0;
                foreach (Opening a in holes)
                    foreach (Opening b in holes)
                        along = Math.Max(along, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * 1000);
                one = along + wide + room;
                two = dz + tall + room;
            }
            var slot = new OpeningSlot
            {
                Number = slots.Count + 1, Count = holes.Count, Keys = holes.Select(o => o.Key).ToList(),
                LengthMm = Math.Round(Math.Max(one, two)), WidthMm = Math.Round(Math.Min(one, two)),
                X = Math.Round(holes.Average(o => o.X), 2), Y = Math.Round(holes.Average(o => o.Y), 2), Z = Math.Round(holes.Average(o => o.Z), 2),
            };
            if (group.HostKind is not ("floor" or "roof")) { slot.LengthMm = Math.Round(one); slot.WidthMm = Math.Round(two); }
            foreach (Opening o in holes) o.Slot = slot.Number;
            slots.Add(slot);
        }
        group.Slots = slots.Count > 0 ? slots : null;
    }

    public static OpeningList From(IEnumerable<Clash> clashes, double? marginMm, double? mergeWithinMm = null)
    {
        var list = new OpeningList { MarginMm = marginMm, MergeWithinMm = mergeWithinMm };
        var groups = new Dictionary<string, OpeningGroup>();
        int unknown = 0, guessed = 0;
        foreach (Clash c in clashes)
        {
            // What was found again and is not a contact by construction. A crossing that was accepted still needs its hole.
            if (c.Status == ClashStatus.Resolved || c.Severity == Severity.Negligible || c.Finding is not null) continue;
            if (c.A.CategoryCode is null || c.B.CategoryCode is null) { unknown++; continue; }
            ElementInfo host, through;
            if (HostKind(c.A.CategoryCode) is not null && Lines.Contains(c.B.CategoryCode)) (host, through) = (c.A, c.B);
            else if (HostKind(c.B.CategoryCode) is not null && Lines.Contains(c.A.CategoryCode)) (host, through) = (c.B, c.A);
            else continue;

            var opening = new Opening
            {
                Key = c.Key, Test = c.Test, Through = Of(through), X = c.X, Y = c.Y, Z = c.Z,
                Severity = c.Severity, Status = c.Status, Assignee = c.Assignee, SizeMm = through.SizeMm,
            };
            if (through.WidthMm is double w && through.HeightMm is double h)
            {
                opening.Shape = "rectangular";
                opening.WidthMm = w;
                opening.HeightMm = h;
                if (marginMm is double m) { opening.OpeningWidthMm = w + 2 * m; opening.OpeningHeightMm = h + 2 * m; }
            }
            else if (through.SizeMm is double size)
            {
                // Pipes and conduits are round; a tray or a duct recorded before its sides were kept is not known.
                bool round = through.CategoryCode is "OST_PipeCurves" or "OST_PipeFitting" or "OST_PipeAccessory" or "OST_Conduit" or "OST_ConduitFitting" or "OST_FlexPipeCurves";
                opening.Shape = round ? "round" : "unknown";
                if (!round) guessed++;
                if (marginMm is double m) opening.OpeningMm = size + 2 * m;
            }

            string id = host.Document.ToLowerInvariant() + "#" + host.Id;
            if (!groups.TryGetValue(id, out OpeningGroup? group))
                groups[id] = group = new OpeningGroup { HostKind = HostKind(host.CategoryCode)!, Host = Of(host) };
            group.Openings.Add(opening);
        }

        foreach (OpeningGroup group in groups.Values)
        {
            group.Count = group.Openings.Count;
            group.Openings = group.Openings.OrderBy(o => o.Z).ThenBy(o => o.X).ThenBy(o => o.Y).ToList();
            if (mergeWithinMm is double within && group.Count > 1) Merge(group, within, marginMm);
        }
        // Structure first, then what has the most holes.
        list.Groups = groups.Values.OrderBy(g => g.HostKind == "structure" ? 0 : 1).ThenByDescending(g => g.Count)
                            .ThenBy(g => g.Host.Id).ToList();
        list.Total = list.Groups.Sum(g => g.Count);
        list.Hosts = list.Groups.Count;
        list.ByHostKind = list.Groups.GroupBy(g => g.HostKind).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        if (marginMm is null && list.Total > 0)
            list.Notes.Add("No margin was given: the sizes are those of the installations, not of the holes. Ask the user how much room to leave around each one.");
        list.Sealings = list.Groups.Where(g => g.Host.FireRating is not null).Sum(g => g.Count);
        list.Slots = list.Groups.Sum(g => g.Slots?.Count ?? 0);
        if (list.Sealings > 0)
            list.Notes.Add($"{list.Sealings} crossings go through elements with a fire rating: each has to be sealed with a system certified for that rating.");
        if (list.Slots > 0)
            list.Notes.Add("The sizes of the slots are estimates from the centres of the crossings and the sizes of the installations: they must be checked on the drawing.");
        if (guessed > 0)
            list.Notes.Add($"{guessed} crossings were recorded before the two sides of trays and ducts were kept: only their largest side is known. Run the tests again to have width and height.");
        if (unknown > 0)
            list.Notes.Add($"{unknown} clashes were recorded without the category code and could not be read: run the tests again.");
        return list;
    }
}
