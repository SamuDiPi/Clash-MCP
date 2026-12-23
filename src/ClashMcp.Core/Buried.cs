using System.Text.Json.Serialization;

namespace ClashMcp.Core;

// Buried networks are checked on distances, not on overlaps: two lines that never touch can still
// be too close, too shallow or too flat. None of the limits has a value of its own: every one is
// given by the person for the project, and a check without its limit is skipped and said so.

/// <summary>The smallest free distance between two networks. "*" stands for any network.</summary>
public sealed class NetworkDistance
{
    public string A { get; set; } = "*";
    public string B { get; set; } = "*";
    /// <summary>Where the two lines cross or merely come near.</summary>
    public double? CrossingMm { get; set; }
    /// <summary>Where they run side by side.</summary>
    public double? ParallelMm { get; set; }
}

/// <summary>A limit for one network, or for all with "*".</summary>
public sealed class NetworkLimit
{
    public string Network { get; set; } = "*";
    public double Value { get; set; }
}

public sealed class BuriedSettings
{
    /// <summary>Categories of the straight pieces that are buried: conduits, pipes.</summary>
    public List<string> Categories { get; set; } = new();
    /// <summary>Only the pieces whose parameter with this name contains this text, like Posa / interr.</summary>
    public string? FilterParameter { get; set; }
    public string? FilterContains { get; set; }
    public string? Level { get; set; }
    public bool IncludeLinks { get; set; } = true;
    /// <summary>The parameter that tells one network from another. Without a value, the system name or the category is used.</summary>
    public string NetworkParameter { get; set; } = "Impianto";
    public List<NetworkDistance> Distances { get; set; } = new();
    /// <summary>Smallest depth of the top of the piece below the ground, in millimetres.</summary>
    public List<NetworkLimit> MinCoverMm { get; set; } = new();
    /// <summary>Smallest slope, in percent, for the networks that flow by gravity.</summary>
    public List<NetworkLimit> MinSlopePercent { get; set; } = new();
    /// <summary>"surface": the ground is what is modelled above the piece. "elevation": a fixed height.</summary>
    public string Ground { get; set; } = "surface";
    /// <summary>For ground = elevation: the height of the ground in the coordinates of the model, millimetres.</summary>
    public double? GroundElevationMm { get; set; }
    /// <summary>For ground = surface: the categories that are ground. Empty: terrain and floors.</summary>
    public List<string> GroundCategories { get; set; } = new();
    /// <summary>Longest stretch of conduit between two chambers, metres.</summary>
    public double? MaxPullLengthM { get; set; }
    /// <summary>Most bends between two chambers.</summary>
    public int? MaxBends { get; set; }
    /// <summary>Chambers are the families whose name contains this text.</summary>
    public string? ChamberNameContains { get; set; } = "pozzett";
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (Categories.Count == 0) errors.Add("give the categories of the buried pieces");
        if (Ground is not ("surface" or "elevation")) errors.Add("ground must be surface or elevation");
        if (Ground == "elevation" && MinCoverMm.Count > 0 && GroundElevationMm is null) errors.Add("with ground = elevation give groundElevationMm");
        if (string.IsNullOrWhiteSpace(FilterParameter) != string.IsNullOrWhiteSpace(FilterContains)) errors.Add("filterParameter and filterContains go together");
        if (Distances.Any(d => d.CrossingMm is null && d.ParallelMm is null)) errors.Add("a distance needs crossingMm or parallelMm");
        if (Distances.Any(d => d.CrossingMm < 0 || d.ParallelMm < 0) || MinCoverMm.Any(l => l.Value < 0) || MinSlopePercent.Any(l => l.Value < 0)
            || MaxPullLengthM < 0 || MaxBends < 0) errors.Add("limits cannot be negative");
        return errors;
    }
}

/// <summary>A straight buried piece, in millimetres, in the coordinates of the host model.</summary>
public sealed class BuriedRun
{
    public ElementInfo Element { get; set; } = new();
    public string Network { get; set; } = "";
    public double X0 { get; set; }
    public double Y0 { get; set; }
    public double Z0 { get; set; }
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double Z1 { get; set; }
    public bool Round { get; set; } = true;
    /// <summary>Half the outside size across, and half the outside size in height. Equal for a round piece.</summary>
    public double HalfWidthMm { get; set; }
    public double HalfHeightMm { get; set; }
    /// <summary>Smallest depth of the top of the piece below the ground along its length. Null: no ground was found above it.</summary>
    public double? CoverMm { get; set; }
    /// <summary>The straight piece joined to each end, through fittings that only bend. Null at a junction, a device or a free end.</summary>
    public string? NextAtStart { get; set; }
    public string? NextAtEnd { get; set; }

    public string Ref => BuriedEngine.RefOf(Element);
}

public sealed class BuriedChamber
{
    public ElementInfo Element { get; set; } = new();
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MinZ { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }
    public double MaxZ { get; set; }
}

public sealed class BuriedModel
{
    public List<BuriedRun> Runs { get; set; } = new();
    public List<BuriedChamber> Chambers { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public sealed class BuriedElement
{
    public long Id { get; set; }
    public string Document { get; set; } = "";
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public string Network { get; set; } = "";
}

public sealed class BuriedFinding
{
    public string Key { get; set; } = "";
    /// <summary>crossing, parallel, cover, slope, pull, bends.</summary>
    public string Kind { get; set; } = "";
    public List<BuriedElement> Elements { get; set; } = new();
    /// <summary>How many elements the finding is about, when more than those listed.</summary>
    public int? ElementCount { get; set; }
    public double Measured { get; set; }
    public double Required { get; set; }
    /// <summary>mm, %, m or bends.</summary>
    public string Unit { get; set; } = "mm";
    /// <summary>For a parallel run: for how many metres the two lines stay side by side.</summary>
    public double? LengthM { get; set; }
    /// <summary>Where, in metres.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    /// <summary>True when the finding was not there at the check before.</summary>
    public bool New { get; set; }
    /// <summary>State and severity it has in the register, where it can be noted, assigned and accepted like a clash.</summary>
    public string? Status { get; set; }
    public string? Severity { get; set; }
    /// <summary>The two elements the register files it under: the same one twice when it is about one element.</summary>
    [JsonIgnore] public ElementInfo First { get; set; } = new();
    [JsonIgnore] public ElementInfo Last { get; set; } = new();
}

public sealed class BuriedReport
{
    public DateTime At { get; set; }
    public int Runs { get; set; }
    public int Chambers { get; set; }
    public List<string> Networks { get; set; } = new();
    public int Total { get; set; }
    public Dictionary<string, int> ByKind { get; set; } = new();
    /// <summary>Findings that were not there at the check before, findings of that check that are gone, and old ones that came back.</summary>
    public int New { get; set; }
    public int Gone { get; set; }
    public int Reopened { get; set; }
    /// <summary>The name of the test the findings are filed under in the register.</summary>
    public string Test { get; set; } = "";
    public List<BuriedFinding> Findings { get; set; } = new();
    /// <summary>Checks that were not made because their limit is not set: ask the user for it.</summary>
    public List<string> Skipped { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public static class BuriedEngine
{
    readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Dot(V o) => X * o.X + Y * o.Y + Z * o.Z;
        public double Length => Math.Sqrt(Dot(this));
        public V Unit => Length < 1e-9 ? new V(0, 0, 1) : this * (1 / Length);
    }

    /// <summary>Two lines within 15 degrees of each other run side by side.</summary>
    const double ParallelCos = 0.9659;
    /// <summary>They must do so for at least this long to count as a parallel run.</summary>
    const double ParallelMinMm = 300;
    /// <summary>A change of direction smaller than this is not a bend.</summary>
    const double BendDeg = 5;
    /// <summary>A piece ends at a chamber when its end is inside it, or this close to it.</summary>
    const double ChamberReachMm = 150;
    const double Tolerance = 1;

    public static string RefOf(ElementInfo e) => e.Document.ToLowerInvariant() + "#" + e.Id;

    static V Start(BuriedRun r) => new(r.X0, r.Y0, r.Z0);
    static V End(BuriedRun r) => new(r.X1, r.Y1, r.Z1);
    static V EndOf(BuriedRun r, int end) => end == 0 ? Start(r) : End(r);

    static BuriedElement Of(BuriedRun r) => new()
    {
        Id = r.Element.Id, Document = r.Element.Document, Category = r.Element.Category, Name = r.Element.Name, Network = r.Network,
    };

    static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The least depth below the ground the settings ask for this network, or null when they ask none.</summary>
    public static double? MinCover(BuriedSettings settings, string network) => Limit(settings.MinCoverMm, network);

    static double? Limit(List<NetworkLimit> limits, string network) =>
        (limits.FirstOrDefault(l => Same(l.Network, network)) ?? limits.FirstOrDefault(l => l.Network.Trim() == "*"))?.Value;

    /// <summary>The distance rule for two networks: the one that names both wins over the one that names one, and that over "*".</summary>
    static NetworkDistance? Rule(List<NetworkDistance> rules, string a, string b)
    {
        NetworkDistance? best = null;
        int bestScore = -1;
        foreach (NetworkDistance rule in rules)
        {
            int score = Math.Max(Score(rule.A, a, rule.B, b), Score(rule.A, b, rule.B, a));
            if (score > bestScore) { best = rule; bestScore = score; }
        }
        return best;

        static int Score(string ruleA, string a, string ruleB, string b)
        {
            int one = Same(ruleA, a) ? 1 : ruleA.Trim() == "*" ? 0 : -10;
            int two = Same(ruleB, b) ? 1 : ruleB.Trim() == "*" ? 0 : -10;
            return one + two;
        }
    }

    static (double Distance, V OnA, V OnB) Closest(V p1, V q1, V p2, V q2)
    {
        V d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        double a = d1.Dot(d1), e = d2.Dot(d2), f = d2.Dot(r), s, t;
        const double eps = 1e-9;
        static double Clamp(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
        if (a <= eps && e <= eps) { s = 0; t = 0; }
        else if (a <= eps) { s = 0; t = Clamp(f / e); }
        else
        {
            double c = d1.Dot(r);
            if (e <= eps) { t = 0; s = Clamp(-c / a); }
            else
            {
                double b = d1.Dot(d2), denom = a * e - b * b;
                s = denom > eps * a * e ? Clamp((b * f - c * e) / denom) : 0;
                t = (b * s + f) / e;
                if (t < 0) { t = 0; s = Clamp(-c / a); }
                else if (t > 1) { t = 1; s = Clamp((b - c) / a); }
            }
        }
        V onA = p1 + d1 * s, onB = p2 + d2 * t;
        return ((onA - onB).Length, onA, onB);
    }

    /// <summary>How far the outside of the piece reaches from its axis in a direction.</summary>
    static double Reach(BuriedRun r, V direction) =>
        r.Round ? r.HalfWidthMm : r.HalfWidthMm * Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y) + r.HalfHeightMm * Math.Abs(direction.Z);

    static BuriedFinding Finding(string kind, IEnumerable<BuriedRun> runs, double measured, double required, string unit, V at)
    {
        List<BuriedRun> all = runs.ToList();
        var finding = new BuriedFinding
        {
            Kind = kind, Measured = Math.Round(measured, 1), Required = required, Unit = unit,
            X = Math.Round(at.X / 1000, 2), Y = Math.Round(at.Y / 1000, 2), Z = Math.Round(at.Z / 1000, 2),
            Elements = all.Take(20).Select(Of).ToList(),
            ElementCount = all.Count > 20 ? all.Count : null,
            First = all[0].Element, Last = all[^1].Element,
        };
        IEnumerable<string> refs = kind is "pull" or "bends" ? new[] { all[0].Ref, all[^1].Ref } : all.Select(r => r.Ref);
        finding.Key = kind + ":" + string.Join("|", refs.OrderBy(r => r, StringComparer.Ordinal));
        return finding;
    }

    public static List<BuriedFinding> Check(BuriedModel model, BuriedSettings settings, List<string> skipped)
    {
        var findings = new List<BuriedFinding>();
        Distances(model, settings, findings, skipped);
        Cover(model, settings, findings, skipped);
        Slopes(model, settings, findings, skipped);
        Pulls(model, settings, findings, skipped);
        // The worst first: what is furthest from its limit.
        return findings.OrderBy(f => f.Required <= 0 ? 0 : f.Unit is "m" or "bends" ? f.Required / Math.Max(f.Measured, 1e-9) : f.Measured / f.Required)
                       .ThenBy(f => f.Key, StringComparer.Ordinal).ToList();
    }

    static void Distances(BuriedModel model, BuriedSettings settings, List<BuriedFinding> findings, List<string> skipped)
    {
        if (settings.Distances.Count == 0)
        {
            skipped.Add("distances between networks: no distance is set. Ask the user the smallest distance where two networks cross and where they run side by side, for each pair of networks that matters.");
            return;
        }
        double widest = settings.Distances.Max(d => Math.Max(d.CrossingMm ?? 0, d.ParallelMm ?? 0));
        List<BuriedRun> runs = model.Runs;
        for (int i = 0; i < runs.Count; i++)
        {
            BuriedRun a = runs[i];
            V a0 = Start(a), a1 = End(a);
            double reachA = Math.Max(a.HalfWidthMm, a.HalfHeightMm);
            for (int j = i + 1; j < runs.Count; j++)
            {
                BuriedRun b = runs[j];
                if (Rule(settings.Distances, a.Network, b.Network) is not NetworkDistance rule) continue;
                double far = widest + reachA + Math.Max(b.HalfWidthMm, b.HalfHeightMm);
                if (Math.Min(a.X0, a.X1) - far > Math.Max(b.X0, b.X1) || Math.Max(a.X0, a.X1) + far < Math.Min(b.X0, b.X1) ||
                    Math.Min(a.Y0, a.Y1) - far > Math.Max(b.Y0, b.Y1) || Math.Max(a.Y0, a.Y1) + far < Math.Min(b.Y0, b.Y1) ||
                    Math.Min(a.Z0, a.Z1) - far > Math.Max(b.Z0, b.Z1) || Math.Max(a.Z0, a.Z1) + far < Math.Min(b.Z0, b.Z1)) continue;
                V b0 = Start(b), b1 = End(b);
                if (Joined(a, b, a0, a1, b0, b1)) continue;

                (double axis, V onA, V onB) = Closest(a0, a1, b0, b1);
                V between = axis < 1e-6 ? new V(0, 0, 1) : (onB - onA).Unit;
                double free = axis - Reach(a, between) - Reach(b, between);

                V along = (a1 - a0).Unit;
                double lengthA = (a1 - a0).Length, ta = (b0 - a0).Dot(along), tb = (b1 - a0).Dot(along);
                double side = Math.Min(Math.Max(ta, tb), lengthA) - Math.Max(Math.Min(ta, tb), 0);
                bool parallel = Math.Abs(along.Dot((b1 - b0).Unit)) >= ParallelCos && side >= ParallelMinMm;

                double? required = parallel ? rule.ParallelMm : rule.CrossingMm;
                if (required is null || free >= required.Value - Tolerance) continue;
                BuriedFinding finding = Finding(parallel ? "parallel" : "crossing", new[] { a, b }, free, required.Value, "mm", (onA + onB) * 0.5);
                if (parallel) finding.LengthM = Math.Round(side / 1000, 2);
                findings.Add(finding);
            }
        }
    }

    /// <summary>Pieces of one line: joined end to end, or one leaving from the side of the other.</summary>
    static bool Joined(BuriedRun a, BuriedRun b, V a0, V a1, V b0, V b1)
    {
        if (a.NextAtStart == b.Ref || a.NextAtEnd == b.Ref || b.NextAtStart == a.Ref || b.NextAtEnd == a.Ref) return true;
        if (!Same(a.Network, b.Network)) return false;
        double near = 300 + Math.Max(a.HalfWidthMm, a.HalfHeightMm) + Math.Max(b.HalfWidthMm, b.HalfHeightMm);
        return Closest(a0, a0, b0, b1).Distance < near || Closest(a1, a1, b0, b1).Distance < near
            || Closest(b0, b0, a0, a1).Distance < near || Closest(b1, b1, a0, a1).Distance < near;
    }

    static void Cover(BuriedModel model, BuriedSettings settings, List<BuriedFinding> findings, List<string> skipped)
    {
        if (settings.MinCoverMm.Count == 0)
        {
            skipped.Add("depth below the ground: no smallest depth is set. Ask the user how deep the top of the pieces must be, for each network or for all.");
            return;
        }
        foreach (BuriedRun run in model.Runs)
        {
            if (Limit(settings.MinCoverMm, run.Network) is not double required || run.CoverMm is not double cover) continue;
            if (cover < required - Tolerance)
                findings.Add(Finding("cover", new[] { run }, cover, required, "mm", (Start(run) + End(run)) * 0.5));
        }
    }

    static void Slopes(BuriedModel model, BuriedSettings settings, List<BuriedFinding> findings, List<string> skipped)
    {
        if (settings.MinSlopePercent.Count == 0)
        {
            skipped.Add("slopes: no smallest slope is set. If some networks flow by gravity, ask the user which ones and the smallest slope in percent.");
            return;
        }
        foreach (BuriedRun run in model.Runs)
        {
            if (Limit(settings.MinSlopePercent, run.Network) is not double required) continue;
            V d = End(run) - Start(run);
            double flat = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (flat < 1) continue; // a vertical piece
            double slope = Math.Abs(d.Z) / flat * 100;
            if (slope < required - 0.005)
                findings.Add(Finding("slope", new[] { run }, Math.Round(slope, 2), required, "%", (Start(run) + End(run)) * 0.5));
        }
    }

    static void Pulls(BuriedModel model, BuriedSettings settings, List<BuriedFinding> findings, List<string> skipped)
    {
        if (settings.MaxPullLengthM is null && settings.MaxBends is null)
        {
            skipped.Add("stretches between chambers: no limit is set. Ask the user the longest stretch of conduit between two chambers and the most bends allowed.");
            return;
        }
        // Only conduits are pulled through; pieces without a known category are taken as conduits.
        List<BuriedRun> conduits = model.Runs.Where(r => r.Element.CategoryCode is null or "OST_Conduit").ToList();
        Dictionary<string, BuriedRun> byRef = new();
        foreach (BuriedRun r in conduits) byRef[r.Ref] = r;

        bool AtChamber(V p) => model.Chambers.Any(c =>
            p.X >= c.MinX - ChamberReachMm && p.X <= c.MaxX + ChamberReachMm && p.Y >= c.MinY - ChamberReachMm && p.Y <= c.MaxY + ChamberReachMm &&
            p.Z >= c.MinZ - ChamberReachMm && p.Z <= c.MaxZ + ChamberReachMm);
        BuriedRun? Next(BuriedRun r, int end) =>
            (end == 0 ? r.NextAtStart : r.NextAtEnd) is string next && byRef.TryGetValue(next, out BuriedRun? found) && !AtChamber(EndOf(r, end)) ? found : null;

        var walked = new HashSet<(string, int)>();
        foreach (BuriedRun first in conduits)
            for (int startEnd = 0; startEnd < 2; startEnd++)
            {
                // A stretch starts where a piece has nothing before it, or is at a chamber.
                if (Next(first, startEnd) is not null || walked.Contains((first.Ref, startEnd))) continue;
                var chain = new List<BuriedRun>();
                var seen = new HashSet<string>();
                BuriedRun current = first;
                int exit = 1 - startEnd;
                double length = 0;
                int bends = 0;
                while (true)
                {
                    chain.Add(current);
                    seen.Add(current.Ref);
                    length += (End(current) - Start(current)).Length;
                    if (Next(current, exit) is not BuriedRun next || seen.Contains(next.Ref)) break;
                    V leaves = EndOf(current, exit);
                    int entry = (Start(next) - leaves).Length <= (End(next) - leaves).Length ? 0 : 1;
                    length += (EndOf(next, entry) - leaves).Length; // the fitting between the two
                    V before = (EndOf(current, exit) - EndOf(current, 1 - exit)).Unit, after = (EndOf(next, 1 - entry) - EndOf(next, entry)).Unit;
                    double turn = Math.Acos(Math.Clamp(before.Dot(after), -1, 1)) * 180 / Math.PI;
                    if (turn > BendDeg) bends++;
                    current = next;
                    exit = 1 - entry;
                }
                walked.Add((current.Ref, exit));
                walked.Add((first.Ref, startEnd));
                V middle = (EndOf(first, startEnd) + EndOf(current, exit)) * 0.5;
                if (settings.MaxPullLengthM is double longest && length / 1000 > longest + 0.001)
                    findings.Add(Finding("pull", chain, Math.Round(length / 1000, 2), longest, "m", middle));
                if (settings.MaxBends is int most && bends > most)
                    findings.Add(Finding("bends", chain, bends, most, "bends", middle));
            }
    }
}
