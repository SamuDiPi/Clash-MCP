using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ClashMcp.Core;

public sealed class ClashFilter
{
    public string? Test { get; set; }
    public List<ClashStatus>? Statuses { get; set; }
    public List<Severity>? Severities { get; set; }
    public string? Group { get; set; }
    public string? Level { get; set; }
    public string? Rule { get; set; }
    /// <summary>Resolved clashes are left out unless asked for by status or by this flag.</summary>
    public bool IncludeResolved { get; set; }
}

public sealed class RunSummary
{
    public string Test { get; set; } = "";
    public bool Running { get; set; }
    public int Done { get; set; }
    public int Total { get; set; }
    public int Found { get; set; }
    public int New { get; set; }
    public int Reopened { get; set; }
    public int Resolved { get; set; }
    public int BelowTolerance { get; set; }
    public int Unverified { get; set; }
    public int Groups { get; set; }
    public Dictionary<string, int> OpenBySeverity { get; set; } = new();
    public List<string>? Warnings { get; set; }
    public bool Cancelled { get; set; }
    /// <summary>True when only the changed elements were checked again.</summary>
    public bool Partial { get; set; }
    /// <summary>Overlaps by construction (connected or hosted elements) that were left out.</summary>
    public int RelatedSkipped { get; set; }
}

/// <summary>What moving some elements together would do to their clashes in a test.</summary>
public sealed class MoveOutcome
{
    /// <summary>Ids of all the elements moved together.</summary>
    public List<long> Moved { get; set; } = new();
    /// <summary>Why each element is among the moved ones, and where the move pulls on what stays. Null when only the named elements move.</summary>
    public MoveSet? Set { get; set; }
    /// <summary>Keys of the open clashes of the moved elements that would disappear.</summary>
    public List<string> Resolved { get; set; } = new();
    /// <summary>Clashes the move would create.</summary>
    public List<RawClash> Created { get; set; } = new();
    /// <summary>Open clashes of the element that would stay.</summary>
    public int Remaining { get; set; }
    public List<string>? Warnings { get; set; }
    public bool Applied { get; set; }
    /// <summary>The number of the change in the history, when it was made.</summary>
    public int? Record { get; set; }
    public string? UserDecision { get; set; }
    /// <summary>Set in a workshared model: the worksets of the elements and who holds them.</summary>
    public EditStatus? Edit { get; set; }
}

/// <summary>What changed in the register from a moment on.</summary>
public sealed class ChangeReport
{
    public DateTime Since { get; set; }
    public DateTime Until { get; set; }
    /// <summary>Runs recorded in the period.</summary>
    public int Runs { get; set; }
    public int New { get; set; }
    public int Resolved { get; set; }
    public int Reopened { get; set; }
    public int Accepted { get; set; }
    /// <summary>Open clashes now, accepted ones not counted.</summary>
    public int OpenNow { get; set; }
    /// <summary>Open clashes at the start of the period, when the runs before it recorded the figure.</summary>
    public int? OpenThen { get; set; }
    public List<CategoryChange> ByCategories { get; set; } = new();
    /// <summary>Up to fifty keys of each kind, most severe first.</summary>
    public List<string> NewKeys { get; set; } = new();
    public List<string> ResolvedKeys { get; set; } = new();
    public List<string> ReopenedKeys { get; set; } = new();
}

public sealed class CategoryChange
{
    public string Categories { get; set; } = "";
    public int New { get; set; }
    public int Resolved { get; set; }
    public int Reopened { get; set; }
    public int OpenNow { get; set; }
}

/// <summary>
/// Something useful to do now, for a person who does not know what to ask: why, the ready-made
/// request that does it (empty when there is none), and a sentence to say. Written for the person, in Italian.
/// </summary>
public sealed record NextStep(string Why, string Command, string Say);

public sealed class GroupSummary
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public int Count { get; set; }
    public Severity Worst { get; set; }
    public int Unclassified { get; set; }
    public List<string> SampleKeys { get; set; } = new();
}

/// <summary>
/// The clash register of the open model: saved tests, clashes that keep their state from one
/// run to the next, groups, and the rules that classify them. Safe to call from any thread.
/// </summary>
public sealed class ClashService
{
    readonly IModelSource _source;
    readonly IApprover _approver;
    readonly object _lock = new();
    ProjectData _data = new();
    string? _path;
    DateTime _stamp;
    RunState? _run;

    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    sealed class RunState
    {
        public string Test = "";
        public int Done, Total;
        public Task<RunSummary> Task = null!;
        public CancellationTokenSource Cancel = new();
    }

    readonly string _namesPath;
    StudioNames _names;

    /// <param name="namesPath">Where the names of the studio's parameters are kept; by default in the settings of the user.</param>
    public ClashService(IModelSource source, IApprover approver, string? namesPath = null)
    {
        _source = source;
        _approver = approver;
        _namesPath = namesPath ?? StudioNames.DefaultPath;
        _names = StudioNames.Load(_namesPath);
        StudioNames.Current = _names;
    }

    // ---- model and store -------------------------------------------------

    void EnsureIdle()
    {
        RunState? run = _run;
        if (run is not null && !run.Task.IsCompleted)
            throw new InvalidOperationException($"Test '{run.Test}' is still running ({run.Done}/{run.Total}). Call run_status and wait for it.");
    }

    /// <summary>
    /// Loads the register of whatever model is open now, and loads it again when another
    /// person has written to the same file in the meantime.
    /// </summary>
    ModelInfo Sync()
    {
        EnsureIdle();
        ModelInfo model = _source.GetModel();
        lock (_lock)
        {
            DateTime stamp = File.Exists(model.StorePath) ? File.GetLastWriteTimeUtc(model.StorePath) : default;
            if (!string.Equals(model.StorePath, _path, StringComparison.OrdinalIgnoreCase) || stamp != _stamp)
            {
                _data = JsonStore.Load(model.StorePath);
                _path = model.StorePath;
                _stamp = stamp;
            }
        }
        return model;
    }

    void Save()
    {
        JsonStore.Save(_path!, _data);
        _stamp = File.GetLastWriteTimeUtc(_path!);
    }

    public object ModelStatus()
    {
        ModelInfo model = Sync();
        ModelSummary summary = _source.Describe();
        lock (_lock)
        {
            return new
            {
                title = model.Title,
                version = BuildInfo.Version,
                registerFile = model.StorePath,
                levels = summary.Levels,
                links = summary.Links,
                categories = summary.Categories,
                categoryCodes = summary.CategoryCodes,
                tests = _data.Tests.Count,
                openClashes = _data.Clashes.Count(c => c.Status != ClashStatus.Resolved),
                openBySeverity = BySeverity(_data.Clashes.Where(c => c.Status is ClashStatus.New or ClashStatus.Active)),
                rulesApproved = _data.Rules.Count(r => r.State == RuleState.Approved),
                rulesWaitingForApproval = _data.Rules.Count(r => r.State == RuleState.Proposed),
                nextSteps = Steps(),
                geometryExclusionsApproved = _data.Exclusions.Count(x => x.State == RuleState.Approved),
            };
        }
    }

    /// <summary>What is worth doing now, most useful first, read from the state of the register.</summary>
    public List<NextStep> NextSteps()
    {
        Sync();
        lock (_lock) return Steps();
    }

    List<NextStep> Steps()
    {
        var steps = new List<NextStep>();
        if (_data.Tests.Count == 0)
        {
            steps.Add(new("Per questo modello non c'è ancora nessun test salvato.",
                "Primo controllo di un modello", "Fai il primo controllo delle interferenze di questo modello."));
            return steps;
        }

        int never = _data.Tests.Count(t => t.LastRun is null);
        int days = never > 0 ? 0 : (int)(Clock() - _data.Tests.Min(t => t.LastRun!.Value)).TotalDays;
        if (never > 0)
            steps.Add(new(never == 1 ? "Un test salvato non è mai stato lanciato." : $"{never} test salvati non sono mai stati lanciati.",
                "Controllo settimanale", "Lancia tutti i test salvati e dimmi cosa trovi."));
        else if (days >= 7)
            steps.Add(new($"L'ultimo lancio è di {days} giorni fa: il registro non sa cosa è cambiato da allora.",
                "Controllo settimanale", "Rilancia tutti i test e dimmi cosa è cambiato."));

        int waiting = _data.Rules.Count(r => r.State == RuleState.Proposed) + _data.Exclusions.Count(x => x.State == RuleState.Proposed);
        if (waiting > 0)
            steps.Add(new(waiting == 1 ? "Una proposta aspetta la tua decisione." : $"{waiting} proposte aspettano la tua decisione.",
                "", "Mostrami le regole e le esclusioni in attesa di approvazione."));

        List<Clash> open = _data.Clashes.Where(c => c.Status is ClashStatus.New or ClashStatus.Active).ToList();
        int onParts = open.Count(c => c.A.Part is not null || c.B.Part is not null);
        if (onParts > 0)
            steps.Add(new($"{onParts} interferenze aperte cadono su una parte di un elemento che potrebbe non essere un oggetto: raggio di copertura, cono di luce, zona di rispetto.",
                "Togli le interferenze non reali", "Cerca le interferenze che non sono reali e proponimi cosa escludere."));

        int unclassified = open.Count(c => c.Severity == Severity.Unclassified);
        if (unclassified > 0)
            steps.Add(new($"{unclassified} interferenze aperte non hanno ancora una gravità.",
                "Classifica le interferenze", "Aiutami a classificare le interferenze non classificate."));

        int serious = open.Count(c => c.Severity >= Severity.Major);
        if (serious > 0)
            steps.Add(new($"{serious} interferenze aperte sono critiche o maggiori.",
                "Prepara la riunione di coordinamento", "Prepara il riepilogo per la riunione di coordinamento."));

        if (steps.Count == 0)
            steps.Add(new(open.Count == 0 ? "Non ci sono interferenze aperte." : "Le interferenze aperte sono tutte classificate e nessuna è grave.",
                "Controllo settimanale", "Rilancia i test dopo le prossime modifiche al modello."));
        return steps;
    }

    static Dictionary<string, int> BySeverity(IEnumerable<Clash> clashes) =>
        clashes.GroupBy(c => c.Severity).OrderByDescending(g => g.Key).ToDictionary(g => g.Key.ToString(), g => g.Count());

    // ---- tests -----------------------------------------------------------

    public List<TestDefinition> ListTests()
    {
        Sync();
        lock (_lock) return _data.Tests.ToList();
    }

    public static readonly string[] ClearanceFaces = { "front", "back", "sides", "above", "below" };

    public TestDefinition SaveTest(TestDefinition test)
    {
        if (string.IsNullOrWhiteSpace(test.Name)) throw new ArgumentException("The test needs a name.");
        if (test.CategoriesA.Count == 0 || test.CategoriesB.Count == 0)
            throw new ArgumentException("The test needs at least one category on each side.");
        if (test.MinVolumeCm3 < 0) throw new ArgumentException("The tolerance cannot be negative.");
        if (string.Equals(test.Name.Trim(), BuriedTest, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"The name '{BuriedTest}' is kept for the check of buried networks: change its limits with set_buried_settings.");
        test.Kind = test.Kind.Trim().ToLowerInvariant();
        if (test.Kind is not ("hard" or "clearance")) throw new ArgumentException("kind must be hard or clearance.");
        test.Phase = string.IsNullOrWhiteSpace(test.Phase) ? null : test.Phase.Trim();
        test.PhaseFilter = string.IsNullOrWhiteSpace(test.PhaseFilter) ? null : test.PhaseFilter.Trim();
        if (test.Kind == "clearance" && test.ClearanceMm is not > 0)
            throw new ArgumentException("A clearance test needs clearanceMm, the depth of the free space in front of the elements of side A.");
        if (test.Kind == "hard") { test.ClearanceMm = null; test.ClearanceFaces = null; }
        if (test.ClearanceFaces is { Count: > 0 } faces)
        {
            test.ClearanceFaces = faces.Select(x => x.Trim().ToLowerInvariant()).Distinct().ToList();
            if (test.ClearanceFaces.Any(x => !ClearanceFaces.Contains(x)))
                throw new ArgumentException("clearanceFaces can be front, back, sides, above, below.");
        }
        else test.ClearanceFaces = null;
        Sync();
        lock (_lock)
        {
            TestDefinition? old = Find(test.Name);
            if (old is not null)
            {
                test.Name = old.Name;
                test.LastRun = old.LastRun;
                _data.Tests[_data.Tests.IndexOf(old)] = test;
            }
            else _data.Tests.Add(test);
            Save();
            return test;
        }
    }

    /// <summary>Deletes a test together with the clashes it recorded.</summary>
    public int DeleteTest(string name)
    {
        Sync();
        lock (_lock)
        {
            TestDefinition test = Find(name) ?? throw new KeyNotFoundException($"No test named '{name}'.");
            _data.Tests.Remove(test);
            int removed = _data.Clashes.RemoveAll(c => c.Test == test.Name);
            Save();
            return removed;
        }
    }

    TestDefinition? Find(string name) =>
        _data.Tests.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    // ---- running ---------------------------------------------------------

    /// <summary>
    /// Starts a test and waits up to <paramref name="waitSeconds"/> for it. A search that takes
    /// longer keeps running: the summary comes back with Running set, and RunStatus gets the rest.
    /// </summary>
    public RunSummary RunTest(string name, double waitSeconds, bool onlyChanged = false, Action<int, int>? progress = null)
    {
        Sync();
        TestDefinition test;
        var run = new RunState();
        var options = new SearchOptions { Cancel = run.Cancel.Token, OnlyChanged = onlyChanged };
        lock (_lock)
        {
            test = Find(name) ?? throw new KeyNotFoundException($"No test named '{name}'.");
            if (test.Kind == "buried") throw new InvalidOperationException("This is the check of the buried networks: run it with check_buried.");
            options.Exclusions = _data.Exclusions.Where(x => x.State == RuleState.Approved).ToList();
        }
        run.Test = test.Name;
        options.Progress = (done, total) => { run.Done = done; run.Total = total; };
        run.Task = Task.Run(() =>
        {
            var clock = Stopwatch.StartNew();
            SearchResult found;
            try
            {
                found = _source.FindClashes(test, options);
            }
            catch (OperationCanceledException)
            {
                Log.Write($"ricerca '{test.Name}': fermata dopo {clock.Elapsed.TotalSeconds:0.0} s, a {run.Done} di {run.Total}");
                throw;
            }
            catch (Exception e)
            {
                Log.Error($"ricerca '{test.Name}' ({test.Kind}, dopo {clock.Elapsed.TotalSeconds:0.0} s, a {run.Done} di {run.Total})", e);
                throw;
            }
            RunSummary summary;
            lock (_lock)
            {
                summary = Merge(test, found);
                if (found.Warnings.Count > 0) summary.Warnings = found.Warnings;
                Save();
                Log.Write($"ricerca '{test.Name}' ({test.Kind}{(summary.Partial ? ", parziale" : "")}): {clock.Elapsed.TotalSeconds:0.0} s, " +
                          $"{found.Clashes.Count} grezze, {summary.Found} registrate, {summary.New} nuove, {summary.Resolved} risolte, " +
                          $"{summary.Unverified} non verificate, {summary.RelatedSkipped} per costruzione, {summary.BelowTolerance} sotto tolleranza");
                foreach (string warning in found.Warnings) Log.Write($"ricerca '{test.Name}': avviso, {warning}");
            }
            Recolor();
            return summary;
        });
        _run = run;
        return Wait(run, waitSeconds, progress);
    }

    /// <summary>Asks the running search to stop. The register stays as it was before the run.</summary>
    public bool CancelRun()
    {
        RunState? run = _run;
        if (run is null || run.Task.IsCompleted) return false;
        run.Cancel.Cancel();
        return true;
    }

    public RunSummary RunStatus(double waitSeconds, Action<int, int>? progress = null)
    {
        RunState run = _run ?? throw new InvalidOperationException("No test has been started in this session.");
        return Wait(run, waitSeconds, progress);
    }

    /// <summary>Waits for the run, telling how far it is each time that changes.</summary>
    static RunSummary Wait(RunState run, double waitSeconds, Action<int, int>? progress)
    {
        double limit = Math.Clamp(waitSeconds, 0, 300);
        var clock = Stopwatch.StartNew();
        int told = -1;
        try
        {
            while (true)
            {
                double left = limit - clock.Elapsed.TotalSeconds;
                if (run.Task.Wait(TimeSpan.FromSeconds(Math.Clamp(left, 0, 0.5)))) return run.Task.Result;
                if (progress is not null && run.Total > 0 && run.Done != told)
                {
                    told = run.Done;
                    progress(told, run.Total);
                }
                if (left <= 0) break;
            }
        }
        catch (AggregateException e) when (e.InnerException is OperationCanceledException)
        {
            return new RunSummary { Test = run.Test, Cancelled = true, Done = run.Done, Total = run.Total };
        }
        catch (AggregateException e) when (e.InnerException is not null)
        {
            throw new InvalidOperationException($"Test '{run.Test}' failed: {e.InnerException.Message}", e.InnerException);
        }
        return new RunSummary { Test = run.Test, Running = true, Done = run.Done, Total = run.Total };
    }

    /// <summary>The clashes of a search that a test records: above the tolerance, and not by construction.</summary>
    static bool Counts(TestDefinition test, RawClash r, RunSummary? summary = null)
    {
        // An unverified clash has no trustworthy volume, so the tolerance cannot dismiss it.
        if (r.Verified && r.VolumeCm3 < test.MinVolumeCm3) { if (summary is not null) summary.BelowTolerance++; return false; }
        if (r.Relation is not null && !test.IncludeRelated) { if (summary is not null) summary.RelatedSkipped++; return false; }
        return true;
    }

    /// <summary>Folds the result of a run into the register, keeping what was known about each clash.</summary>
    RunSummary Merge(TestDefinition test, SearchResult found)
    {
        DateTime now = Clock();
        var summary = new RunSummary { Test = test.Name, Partial = found.CheckedRefs is not null };
        HashSet<string>? rechecked = found.CheckedRefs is null ? null : new HashSet<string>(found.CheckedRefs);
        bool Rechecked(ElementInfo e) => rechecked!.Contains(e.Ref()) || rechecked.Contains(e.IdRef());
        var byKey = _data.Clashes.Where(c => c.Test == test.Name).ToDictionary(c => c.Key);
        var seen = new HashSet<string>();

        foreach (RawClash r in found.Clashes)
        {
            if (!Counts(test, r, summary)) continue;
            // Two measures on the same element (too shallow and too flat) are two entries.
            string key = Clash.MakeKey(r.Finding is null ? test.Name : test.Name + "/" + r.Finding.Kind, r.A, r.B);
            if (!seen.Add(key)) continue;
            if (byKey.TryGetValue(key, out Clash? clash))
            {
                if (clash.Status == ClashStatus.Resolved) { clash.Status = ClashStatus.Active; clash.ResolvedAt = null; clash.ReopenedAt = now; summary.Reopened++; }
                else if (clash.Status == ClashStatus.New) clash.Status = ClashStatus.Active;
            }
            else
            {
                clash = new Clash { Key = key, Test = test.Name, Status = ClashStatus.New, FirstSeen = now };
                _data.Clashes.Add(clash);
                summary.New++;
            }
            clash.A = r.A; clash.B = r.B;
            clash.VolumeCm3 = r.VolumeCm3; clash.X = r.X; clash.Y = r.Y; clash.Z = r.Z;
            clash.Verified = r.Verified;
            clash.Relation = r.Relation;
            clash.Finding = r.Finding;
            clash.LastSeen = now;
            if (!r.Verified) summary.Unverified++;
        }

        // After a partial search, a clash between two elements that were not checked again is still there.
        foreach (Clash gone in byKey.Values.Where(c => !seen.Contains(c.Key) && c.Status != ClashStatus.Resolved &&
                     (rechecked is null || Rechecked(c.A) || Rechecked(c.B))))
        {
            gone.Status = ClashStatus.Resolved;
            gone.ResolvedAt = now;
            summary.Resolved++;
        }

        List<Clash> open = _data.Clashes.Where(c => c.Test == test.Name && c.Status != ClashStatus.Resolved).ToList();
        foreach (Clash c in open) RuleEngine.Classify(c, _data.Rules);
        Regroup(open);

        test.LastRun = now;
        summary.Found = seen.Count;
        summary.Groups = open.Select(c => c.Group).Distinct().Count();
        summary.OpenBySeverity = BySeverity(open.Where(c => c.Status != ClashStatus.Approved));
        _data.Runs.Add(new RunRecord
        {
            Test = test.Name, At = now, Found = summary.Found, New = summary.New, Reopened = summary.Reopened, Resolved = summary.Resolved,
            Open = summary.OpenBySeverity.Values.Sum(), OpenBySeverity = summary.OpenBySeverity, Partial = summary.Partial,
        });
        if (_data.Runs.Count > MaxRuns) _data.Runs.RemoveRange(0, _data.Runs.Count - MaxRuns);
        return summary;
    }

    const int MaxRuns = 500;

    static string GroupId(ElementInfo e) => e.Document.Length == 0 ? e.Id.ToString() : e.Document + ":" + e.Id;

    /// <summary>
    /// Groups each clash under the one of its two elements that clashes the most, so a pipe
    /// through forty joists is one problem and not forty.
    /// </summary>
    static void Regroup(List<Clash> clashes)
    {
        var count = new Dictionary<string, int>();
        foreach (Clash c in clashes)
        {
            count[GroupId(c.A)] = count.GetValueOrDefault(GroupId(c.A)) + 1;
            count[GroupId(c.B)] = count.GetValueOrDefault(GroupId(c.B)) + 1;
        }
        foreach (Clash c in clashes)
        {
            string a = GroupId(c.A), b = GroupId(c.B);
            int diff = count[a] - count[b];
            c.Group = diff > 0 || (diff == 0 && string.CompareOrdinal(a, b) <= 0) ? a : b;
        }
    }

    // ---- reading ---------------------------------------------------------

    public List<Clash> Query(ClashFilter filter)
    {
        Sync();
        lock (_lock) return Select(filter);
    }

    List<Clash> Select(ClashFilter f)
    {
        IEnumerable<Clash> q = _data.Clashes;
        if (f.Test is not null) q = q.Where(c => string.Equals(c.Test, f.Test, StringComparison.OrdinalIgnoreCase));
        if (f.Statuses is { Count: > 0 }) q = q.Where(c => f.Statuses.Contains(c.Status));
        else if (!f.IncludeResolved) q = q.Where(c => c.Status != ClashStatus.Resolved);
        if (f.Severities is { Count: > 0 }) q = q.Where(c => f.Severities.Contains(c.Severity));
        if (f.Group is not null) q = q.Where(c => c.Group == f.Group);
        if (f.Level is not null) q = q.Where(c => string.Equals(c.Level(), f.Level, StringComparison.OrdinalIgnoreCase));
        if (f.Rule is not null) q = q.Where(c => string.Equals(c.RuleId, f.Rule, StringComparison.OrdinalIgnoreCase));
        return q.OrderByDescending(c => c.Severity).ThenBy(c => c.Group, StringComparer.Ordinal)
                .ThenByDescending(c => c.VolumeCm3).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
    }

    public Clash GetClash(string key)
    {
        Sync();
        lock (_lock) return ByKey(key);
    }

    Clash ByKey(string key) =>
        _data.Clashes.FirstOrDefault(c => c.Key == key) ?? throw new KeyNotFoundException($"No clash with key '{key}'.");

    /// <summary>Groups the filtered clashes by element, system, level, rule, severity or category pair.</summary>
    public List<GroupSummary> Groups(ClashFilter filter, string by)
    {
        Sync();
        lock (_lock)
        {
            Func<Clash, (string Key, string Label)> keyOf = by switch
            {
                "element" => c => (c.Group, (GroupId(c.A) == c.Group ? c.A : c.B).Label()),
                "system" => c => Pair(c.A.System ?? "(no system)", c.B.System ?? "(no system)"),
                "workset" => c => Pair(c.A.Workset ?? "(no workset)", c.B.Workset ?? "(no workset)"),
                "level" => c => Same(c.Level() ?? "(no level)"),
                "rule" => c => Same(c.RuleId ?? "(no rule)"),
                "severity" => c => Same(c.Severity.ToString()),
                "categories" => c => Pair(c.A.Category, c.B.Category),
                _ => throw new ArgumentException("by must be element, system, workset, level, rule, severity or categories."),
            };
            return Select(filter).GroupBy(c => keyOf(c).Key).Select(g => new GroupSummary
            {
                Key = g.Key,
                Label = keyOf(g.First()).Label,
                Count = g.Count(),
                Worst = g.Max(c => c.Severity),
                Unclassified = g.Count(c => c.Severity == Severity.Unclassified),
                SampleKeys = g.Take(3).Select(c => c.Key).ToList(),
            }).OrderByDescending(g => g.Worst).ThenByDescending(g => g.Count).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        }

        static (string, string) Same(string s) => (s, s);
        static (string, string) Pair(string x, string y)
        {
            if (string.CompareOrdinal(x, y) > 0) (x, y) = (y, x);
            return Same(x + " / " + y);
        }
    }

    public ElementInfo? GetElement(ElementRef element)
    {
        Sync();
        return _source.GetElement(element);
    }

    // ---- history ---------------------------------------------------------

    /// <summary>The recorded runs, latest first.</summary>
    public List<RunRecord> ListRuns(string? test, int limit)
    {
        Sync();
        lock (_lock)
        {
            return _data.Runs.Where(r => test is null || string.Equals(r.Test, test, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(r => r.At).Take(Math.Clamp(limit, 1, MaxRuns)).ToList();
        }
    }

    /// <summary>
    /// What changed from a moment on: clashes that appeared, were resolved, came back, were accepted.
    /// Without a moment, the period starts a day before the latest run, which is the last session of work.
    /// </summary>
    public ChangeReport ChangesSince(DateTime? since, string? test)
    {
        Sync();
        lock (_lock)
        {
            bool Mine(string name) => test is null || string.Equals(name, test, StringComparison.OrdinalIgnoreCase);
            List<RunRecord> runs = _data.Runs.Where(r => Mine(r.Test)).ToList();
            DateTime now = Clock();
            DateTime from = since?.ToUniversalTime() ?? (runs.Count > 0 ? runs.Max(r => r.At).AddDays(-1) : now.AddDays(-1));
            var report = new ChangeReport { Since = from, Until = now, Runs = runs.Count(r => r.At >= from) };

            var rows = new Dictionary<string, CategoryChange>();
            CategoryChange Row(Clash c)
            {
                string x = c.A.Category, y = c.B.Category;
                if (string.CompareOrdinal(x, y) > 0) (x, y) = (y, x);
                string key = x + " / " + y;
                if (!rows.TryGetValue(key, out CategoryChange? row)) rows[key] = row = new CategoryChange { Categories = key };
                return row;
            }
            var fresh = new List<Clash>();
            var gone = new List<Clash>();
            var back = new List<Clash>();
            foreach (Clash c in _data.Clashes.Where(c => Mine(c.Test)))
            {
                bool open = c.Status is ClashStatus.New or ClashStatus.Active;
                if (open) { report.OpenNow++; Row(c).OpenNow++; }
                if (c.Status == ClashStatus.Resolved)
                {
                    if (c.ResolvedAt >= from && c.FirstSeen < from) { gone.Add(c); Row(c).Resolved++; }
                    continue;
                }
                if (c.FirstSeen >= from) { fresh.Add(c); Row(c).New++; }
                else if (c.ReopenedAt >= from) { back.Add(c); Row(c).Reopened++; }
                if (c.Status == ClashStatus.Approved && c.ApprovedAt >= from) report.Accepted++;
            }
            report.New = fresh.Count;
            report.Resolved = gone.Count;
            report.Reopened = back.Count;
            static List<string> Keys(List<Clash> list) =>
                list.OrderByDescending(c => c.Severity).ThenBy(c => c.Key, StringComparer.Ordinal).Take(50).Select(c => c.Key).ToList();
            report.NewKeys = Keys(fresh);
            report.ResolvedKeys = Keys(gone);
            report.ReopenedKeys = Keys(back);
            report.ByCategories = rows.Values.Where(r => r.New + r.Resolved + r.Reopened + r.OpenNow > 0)
                .OrderByDescending(r => r.New + r.Reopened).ThenByDescending(r => r.OpenNow).ThenBy(r => r.Categories, StringComparer.Ordinal).ToList();

            // The figure at the start is known only if the last run of every test before it recorded one.
            int then = 0;
            bool known = true;
            foreach (IGrouping<string, RunRecord> g in runs.Where(r => r.At < from).GroupBy(r => r.Test))
            {
                RunRecord last = g.OrderBy(r => r.At).Last();
                if (last.Open is int n) then += n; else known = false;
            }
            report.OpenThen = known ? then : null;
            return report;
        }
    }

    // ---- changing clashes ------------------------------------------------

    /// <summary>
    /// Sets note and assignee, or reopens accepted clashes. Accepting a clash (status Approved)
    /// is asked to the person at the model and takes effect only if they say yes.
    /// </summary>
    public (int Changed, Decision? Decision) UpdateClashes(IReadOnlyList<string> keys, ClashStatus? status, string? note, string? assignee)
    {
        if (status is ClashStatus.New or ClashStatus.Resolved)
            throw new ArgumentException("New and Resolved are set by running the test, not by hand.");
        Sync();
        List<Clash> targets;
        lock (_lock) targets = keys.Distinct().Select(ByKey).ToList();

        Decision? decision = null;
        if (status == ClashStatus.Approved)
        {
            if (targets.Any(c => c.Status == ClashStatus.Resolved))
                throw new ArgumentException("A resolved clash cannot be accepted.");
            decision = _approver.ConfirmAcceptance(targets, note);
            if (decision != Decision.Approved) return (0, decision);
        }

        lock (_lock)
        {
            foreach (Clash c in targets)
            {
                if (status == ClashStatus.Approved) { c.Status = ClashStatus.Approved; c.ApprovedBy = _approver.UserName; c.ApprovedAt = Clock(); }
                else if (status == ClashStatus.Active && c.Status == ClashStatus.Approved) { c.Status = ClashStatus.Active; c.ApprovedBy = null; c.ApprovedAt = null; }
                if (note is not null) c.Note = note.Length == 0 ? null : note;
                if (assignee is not null) c.Assignee = assignee.Length == 0 ? null : assignee;
            }
            Save();
        }
        return (targets.Count, decision);
    }

    static List<ElementRef> Elements(IEnumerable<Clash> clashes) =>
        clashes.SelectMany(c => new[] { new ElementRef(c.A.Document, c.A.Id), new ElementRef(c.B.Document, c.B.Id) }).Distinct().ToList();

    /// <summary>
    /// Shows in the model the elements of the given clashes, or of a whole group, and returns
    /// a picture of the view when one is asked for and could be taken.
    /// </summary>
    public (int Elements, ViewImage? Image) Show(IReadOnlyList<string>? keys, string? group, bool sectionBox, bool image = false)
    {
        Sync();
        List<ElementRef> elements;
        lock (_lock)
        {
            IEnumerable<Clash> clashes = group is not null
                ? _data.Clashes.Where(c => c.Group == group && c.Status != ClashStatus.Resolved)
                : (keys ?? Array.Empty<string>()).Select(ByKey);
            elements = Elements(clashes);
        }
        if (elements.Count == 0) throw new ArgumentException("Nothing to show: give clash keys or a group with open clashes.");
        ViewImage? picture = _source.Show(elements, sectionBox, image ? ImageKind.Jpeg : ImageKind.None);
        return (elements.Count, picture);
    }

    // ---- rules -----------------------------------------------------------

    public List<Rule> ListRules()
    {
        Sync();
        lock (_lock) return _data.Rules.ToList();
    }

    /// <summary>Records a rule as a proposal. It changes nothing until a person approves it.</summary>
    public (Rule Rule, RulePreview Preview) ProposeRule(Rule rule, string proposedBy)
    {
        List<string> errors = RuleEngine.Validate(rule);
        if (errors.Count > 0) throw new ArgumentException("The rule is not valid: " + string.Join("; ", errors) + ".");
        Sync();
        lock (_lock)
        {
            if (rule.Test is not null)
                rule.Test = (Find(rule.Test) ?? throw new KeyNotFoundException($"No test named '{rule.Test}'.")).Name;
            rule.Id = "R" + _data.NextRuleNumber++;
            rule.State = RuleState.Proposed;
            rule.ProposedBy = proposedBy;
            rule.DecidedBy = null;
            rule.DecidedAt = null;
            rule.CreatedAt = Clock();
            _data.Rules.Add(rule);
            Save();
            return (rule, Preview(rule));
        }
    }

    public (Rule Rule, RulePreview Preview) PreviewRule(string id)
    {
        Sync();
        lock (_lock)
        {
            Rule rule = RuleById(id);
            return (rule, Preview(rule));
        }
    }

    Rule RuleById(string id) =>
        _data.Rules.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"No rule with id '{id}'.");

    RulePreview Preview(Rule rule)
    {
        var preview = new RulePreview();
        List<Rule> others = _data.Rules.Where(r => r.State == RuleState.Approved && r.Id != rule.Id).ToList();
        var current = new List<Clash>();
        foreach (Clash c in _data.Clashes.Where(c => c.Status != ClashStatus.Resolved && RuleEngine.Matches(rule, c)))
        {
            preview.Matches++;
            current.Add(c);
            Rule? other = RuleEngine.Winner(c, others);
            if (other is not null && other.Severity >= rule.Severity) preview.Overridden++;
            else preview.WouldChange++;
            if (preview.SampleKeys.Count < 10) preview.SampleKeys.Add(c.Key);
        }
        preview.CurrentSeverity = BySeverity(current);
        return preview;
    }

    /// <summary>Asks the person at the model to approve a proposed rule, then applies their answer.</summary>
    public (Rule Rule, Decision Decision, RulePreview Preview) RequestRuleApproval(string id)
    {
        Sync();
        Rule rule;
        RulePreview preview;
        lock (_lock)
        {
            rule = RuleById(id);
            if (rule.State != RuleState.Proposed) throw new InvalidOperationException($"Rule {rule.Id} is already {rule.State}.");
            preview = Preview(rule);
        }
        Decision decision = _approver.ConfirmRule(rule, preview);
        lock (_lock)
        {
            if (decision == Decision.Later) return (rule, decision, preview);
            rule.State = decision == Decision.Approved ? RuleState.Approved : RuleState.Rejected;
            rule.DecidedBy = _approver.UserName;
            rule.DecidedAt = Clock();
            if (decision == Decision.Approved) Reclassify();
            Save();
            return (rule, decision, preview);
        }
    }

    // ---- base rules -------------------------------------------------------

    Rule? InRegister(BaseRule b) =>
        _data.Rules.LastOrDefault(r => r.Name.StartsWith("[" + b.Code + "]", StringComparison.OrdinalIgnoreCase) && r.State != RuleState.Rejected)
        ?? _data.Rules.LastOrDefault(r => r.Name.StartsWith("[" + b.Code + "]", StringComparison.OrdinalIgnoreCase));

    /// <summary>A base rule as a rule of this studio: the parameter of laying with the studio's name.</summary>
    Rule Local(BaseRule b)
    {
        Rule rule = b.ToRule();
        foreach (Condition c in rule.Conditions)
            if (string.Equals(c.Field, "param:Posa", StringComparison.OrdinalIgnoreCase)) c.Field = "param:" + _names.Laying;
        return rule;
    }

    /// <summary>The ready-made rules for integrated design, each with what it is in the register now.</summary>
    public List<BaseRuleStatus> ListBaseRules()
    {
        Sync();
        lock (_lock)
            return BaseRules.All.Select(b =>
            {
                Rule? mine = InRegister(b);
                return new BaseRuleStatus
                {
                    Code = b.Code, Group = b.Group, Name = b.Name, Reason = b.Reason, Severity = b.Severity, Conditions = b.Conditions,
                    State = mine?.State.ToString(), RuleId = mine?.Id, Matches = Preview(mine ?? Local(b)).Matches,
                };
            }).ToList();
    }

    /// <summary>
    /// Puts the chosen base rules in the register and asks the person at the model, once for all of
    /// them, whether to approve them. No code: all those not approved yet.
    /// </summary>
    public BaseRulesOutcome ApplyBaseRules(IReadOnlyList<string> codes, string proposedBy)
    {
        List<BaseRule> chosen = codes.Count == 0
            ? BaseRules.All.ToList()
            : codes.Select(c => BaseRules.All.FirstOrDefault(b => string.Equals(b.Code, c.Trim(), StringComparison.OrdinalIgnoreCase))
                                ?? throw new ArgumentException($"No base rule with code '{c}'.")).Distinct().ToList();
        Sync();
        var outcome = new BaseRulesOutcome();
        var asked = new List<(Rule Rule, RulePreview Preview)>();
        lock (_lock)
        {
            foreach (BaseRule b in chosen)
            {
                Rule? mine = InRegister(b);
                if (mine?.State == RuleState.Approved) { outcome.AlreadyApproved.Add(b.Code); continue; }
                if (mine is null || mine.State == RuleState.Rejected)
                {
                    mine = Local(b);
                    mine.Id = "R" + _data.NextRuleNumber++;
                    mine.State = RuleState.Proposed;
                    mine.ProposedBy = proposedBy;
                    mine.CreatedAt = Clock();
                    _data.Rules.Add(mine);
                }
                asked.Add((mine, Preview(mine)));
                outcome.Asked.Add(b.Code);
            }
            Save();
        }
        if (asked.Count == 0) return outcome;
        Decision decision = _approver.ConfirmRules(asked);
        outcome.UserDecision = decision.ToString();
        lock (_lock)
        {
            if (decision == Decision.Later) return outcome;
            Dictionary<string, Severity> was = _data.Clashes.ToDictionary(c => c.Key, c => c.Severity);
            foreach ((Rule rule, _) in asked)
            {
                rule.State = decision == Decision.Approved ? RuleState.Approved : RuleState.Rejected;
                rule.DecidedBy = _approver.UserName;
                rule.DecidedAt = Clock();
            }
            if (decision == Decision.Approved)
            {
                Reclassify();
                outcome.Applied = true;
                outcome.Reclassified = _data.Clashes.Count(c => was[c.Key] != c.Severity);
            }
            Save();
        }
        return outcome;
    }

    /// <summary>Removes a rule that is still a proposal or was rejected.</summary>
    public void WithdrawRule(string id)
    {
        Sync();
        lock (_lock)
        {
            Rule rule = RuleById(id);
            if (rule.State == RuleState.Approved)
                throw new InvalidOperationException($"Rule {rule.Id} is approved: only the person at the model can retire it.");
            _data.Rules.Remove(rule);
            Save();
        }
    }

    /// <summary>Removes an approved rule. For the add-in interface, not for the assistant.</summary>
    public void RetireRule(string id)
    {
        Sync();
        lock (_lock)
        {
            _data.Rules.Remove(RuleById(id));
            Reclassify();
            Save();
        }
    }

    void Reclassify()
    {
        foreach (Clash c in _data.Clashes.Where(c => c.Status != ClashStatus.Resolved)) RuleEngine.Classify(c, _data.Rules);
    }

    // ---- moving elements ----------------------------------------------

    /// <summary>More than this in one move is a redesign, not a fix, and is refused.</summary>
    public const int MaxMoved = 500;

    public static readonly string[] FollowModes = { "none", "run", "connected", "context" };

    /// <summary>What moving the elements together would do to their clashes in a test. Nothing changes in the model.</summary>
    public MoveOutcome TryMove(string testName, IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, string follow = "none")
    {
        Sync();
        return Trial(testName, elements, dxMm, dyMm, dzMm, follow);
    }

    MoveOutcome Trial(string testName, IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, string follow)
    {
        if (dxMm == 0 && dyMm == 0 && dzMm == 0) throw new ArgumentException("The move is zero.");
        follow = (follow ?? "none").Trim().ToLowerInvariant();
        if (!FollowModes.Contains(follow)) throw new ArgumentException("follow must be none, run, connected or context.");
        List<ElementRef> moved = elements.Distinct().ToList();
        if (moved.Count == 0) throw new ArgumentException("Give the id of at least one element to move.");
        MoveSet? set = null;
        if (follow != "none")
        {
            set = _source.Together(moved, dxMm, dyMm, dzMm, follow, MaxMoved);
            moved = set.All().Select(id => new ElementRef("", id)).ToList();
        }
        if (moved.Count > MaxMoved)
            throw new ArgumentException($"More than {MaxMoved} elements would move together: that is a redesign, not a fix. Use a narrower follow, or give the ids of the ones to move.");
        TestDefinition test;
        var options = new SearchOptions();
        lock (_lock)
        {
            test = Find(testName) ?? throw new KeyNotFoundException($"No test named '{testName}'.");
            options.Exclusions = _data.Exclusions.Where(x => x.State == RuleState.Approved).ToList();
        }
        SearchResult after = _source.TryMove(moved, dxMm, dyMm, dzMm, test, options);
        EditStatus edit = _source.EditState(moved);
        lock (_lock)
        {
            var ids = moved.Select(m => (m.Document.ToLowerInvariant(), m.Id)).ToHashSet();
            bool Is(ElementInfo e) => ids.Contains((e.Document.ToLowerInvariant(), e.Id));
            HashSet<string> current = _data.Clashes.Where(c => c.Test == test.Name && c.Status != ClashStatus.Resolved && (Is(c.A) || Is(c.B)))
                                           .Select(c => c.Key).ToHashSet();
            var outcome = new MoveOutcome
            {
                Moved = moved.Select(m => m.Id).ToList(),
                Set = set,
                Warnings = after.Warnings.Count > 0 ? after.Warnings : null,
                Edit = edit.Shared ? edit : null,
            };
            var still = new HashSet<string>();
            foreach (RawClash r in after.Clashes.Where(r => Counts(test, r)))
            {
                string key = Clash.MakeKey(test.Name, r.A, r.B);
                if (current.Contains(key)) still.Add(key);
                else outcome.Created.Add(r);
            }
            outcome.Remaining = still.Count;
            outcome.Resolved = current.Where(k => !still.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            return outcome;
        }
    }

    /// <summary>Moves the elements together after showing the person at the model what the move does to their clashes.</summary>
    public MoveOutcome ApplyMove(string testName, IReadOnlyList<ElementRef> elements, double dxMm, double dyMm, double dzMm, string follow = "none")
    {
        Sync();
        MoveOutcome outcome = Trial(testName, elements, dxMm, dyMm, dzMm, follow);
        // Someone else holds an element, or central is ahead: there is nothing to ask the person yet.
        if (outcome.Edit?.Blocked() is string blocked) throw new InvalidOperationException(blocked);
        List<ElementRef> moved = outcome.Moved.Select(id => new ElementRef("", id)).ToList();
        Decision decision = _approver.ConfirmMove(moved, dxMm, dyMm, dzMm, outcome);
        outcome.UserDecision = decision.ToString();
        if (decision == Decision.Approved)
        {
            _source.Move(moved, dxMm, dyMm, dzMm);
            outcome.Applied = true;
            outcome.Record = Record("move", $"Spostati {moved.Count} elementi di {Mm(dxMm, dyMm, dzMm)} (test {testName})",
                outcome.Moved, null, null, new UndoData { Kind = "move", Moved = outcome.Moved.ToList(), DxMm = -dxMm, DyMm = -dyMm, DzMm = -dzMm });
        }
        return outcome;
    }

    // ---- going over an obstacle ---------------------------------------

    /// <summary>Where a jump can go when it is asked by direction; "auto" tries them all.</summary>
    public static readonly string[] Directions = { "over", "under", "left", "right" };

    /// <summary>What a jump of a tray, conduit, pipe or duct over one or more obstacles would do. Nothing changes in the model.</summary>
    public BypassOutcome TryBypass(string testName, long id, ElementRef obstacle, double dxMm, double dyMm, double dzMm, double? marginMm = null, double? angleDeg = null,
                                   IReadOnlyList<ElementRef>? moreObstacles = null, string? direction = null, double? clearanceMm = null)
    {
        Sync();
        return BypassTrial(testName, id, obstacle, dxMm, dyMm, dzMm, marginMm, angleDeg, moreObstacles, direction, clearanceMm).Outcome;
    }

    (BypassOutcome Outcome, BypassRequest Request) BypassTrial(string testName, long id, ElementRef obstacle, double dxMm, double dyMm, double dzMm, double? marginMm, double? angleDeg,
                                                               IReadOnlyList<ElementRef>? moreObstacles, string? direction, double? clearanceMm)
    {
        direction = string.IsNullOrWhiteSpace(direction) ? null : direction.Trim().ToLowerInvariant();
        bool offset = dxMm != 0 || dyMm != 0 || dzMm != 0;
        if (offset && direction is not null) throw new ArgumentException("Give either the offset (dxMm, dyMm, dzMm) or a direction, not both.");
        if (!offset && direction is null)
            throw new ArgumentException("Say where the piece must pass: a direction (over, under, left, right or auto) with clearanceMm, or the offset: dzMm to go over or under, dxMm or dyMm to go round.");
        if (direction is not null && direction != "auto" && !Directions.Contains(direction)) throw new ArgumentException("direction must be over, under, left, right or auto.");
        if (direction is not null && clearanceMm is null) throw new ArgumentException("With a direction give clearanceMm, the distance to keep from the obstacles: ask the user, never choose it yourself.");
        if (clearanceMm < 0) throw new ArgumentException("clearanceMm cannot be negative.");
        double angle = angleDeg ?? 45, margin = marginMm ?? 100;
        if (angle < 15 || angle > 90) throw new ArgumentException("angle must be between 15 and 90 degrees.");
        if (margin < 0) throw new ArgumentException("marginMm cannot be negative.");
        if (id <= 0 || obstacle.Id <= 0) throw new ArgumentException("Give the id of the piece and the id of the obstacle.");
        var request = new BypassRequest
        {
            Id = id, Obstacle = obstacle, DxMm = dxMm, DyMm = dyMm, DzMm = dzMm, MarginMm = margin, AngleDeg = angle,
            MoreObstacles = (moreObstacles ?? Array.Empty<ElementRef>()).Where(o => o.Id > 0 && o != obstacle).Distinct().ToList(),
            Direction = direction == "auto" ? null : direction, ClearanceMm = clearanceMm,
        };
        TestDefinition test;
        var options = new SearchOptions();
        lock (_lock)
        {
            test = Find(testName) ?? throw new KeyNotFoundException($"No test named '{testName}'.");
            options.Exclusions = _data.Exclusions.Where(x => x.State == RuleState.Approved).ToList();
            request.Buried = _data.Buried;
        }

        BypassOutcome outcome;
        BypassPlan plan;
        if (direction != "auto")
        {
            plan = _source.TryBypass(request, test, options);
            outcome = BypassOutcomeOf(plan, request, test);
        }
        else
        {
            // Every direction is tried; the one that clears the obstacles touching the least wins, then the lowest.
            var tries = new List<(BypassRequest Request, BypassPlan? Plan, BypassOutcome? Outcome, string? Error)>();
            foreach (string d in Directions)
            {
                BypassRequest r = request.Toward(d);
                try
                {
                    BypassPlan p = _source.TryBypass(r, test, options);
                    tries.Add((r, p, BypassOutcomeOf(p, r, test), null));
                }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException)
                {
                    tries.Add((r, null, null, e.Message));
                }
            }
            var good = tries.Where(t => t.Outcome is not null)
                            .OrderByDescending(t => t.Outcome!.ObstacleCleared).ThenBy(t => t.Outcome!.Hits.Count).ThenBy(t => t.Outcome!.RiseMm).ToList();
            if (good.Count == 0)
                throw new InvalidOperationException("No direction works: " + string.Join(" ", tries.Select(t => $"{t.Request.Direction}: {t.Error}")));
            (request, plan, outcome) = (good[0].Request, good[0].Plan!, good[0].Outcome!);
            outcome.Alternatives = good.Concat(tries.Where(t => t.Outcome is null)).Select(t => new BypassChoice
            {
                Direction = t.Request.Direction ?? "", RiseMm = t.Outcome?.RiseMm, Hits = t.Outcome?.Hits.Count, ObstacleCleared = t.Outcome?.ObstacleCleared, Error = t.Error,
            }).ToList();
        }
        EditStatus edit = _source.EditState(plan.Touched.Select(t => new ElementRef("", t)).ToList());
        outcome.Edit = edit.Shared ? edit : null;
        return (outcome, request);
    }

    BypassOutcome BypassOutcomeOf(BypassPlan plan, BypassRequest request, TestDefinition test)
    {
        var temporary = plan.Temporary.ToHashSet();
        bool IsNew(ElementInfo e) => e.Document.Length == 0 && temporary.Contains(e.Id);
        var outcome = new BypassOutcome
        {
            Id = request.Id, Obstacle = request.Obstacle.Id, MoreObstacles = request.MoreObstacles.Count > 0 ? request.MoreObstacles : null, Kind = plan.Kind,
            Direction = plan.Direction ?? request.Direction, ClearanceMm = request.ClearanceMm,
            LengthMm = plan.LengthMm, RiseMm = plan.RiseMm, LeavesAtMm = plan.LeavesAtMm, ReturnsAtMm = plan.ReturnsAtMm, TopLengthMm = plan.TopLengthMm,
            RequestedRiseMm = plan.RequestedRiseMm, MinRiseMm = plan.MinRiseMm, FittingMm = plan.FittingMm,
            MarginMm = plan.MarginMm > 0 ? plan.MarginMm : request.MarginMm, AngleDeg = request.AngleDeg,
            Parameters = KeptParameters.Names(plan.Kind, _names),
            NewSegments = plan.Pieces.Count > 1 ? 3 : 4,
            Pieces = plan.Pieces.Count > 1 ? plan.Pieces : null,
            Removed = Some(plan.Removed), Carried = Some(plan.Carried), ByHand = Some(plan.ByHand), Lost = Some(plan.Lost),
            Warnings = plan.Warnings.Count > 0 ? plan.Warnings : null,
        };
        static List<long>? Some(List<long> ids) => ids.Count > 0 ? ids : null;
        if (plan.Network is string network && request.Buried is BuriedSettings buried)
        {
            outcome.Network = network;
            outcome.CoverMm = plan.CoverMm;
            outcome.CoverRequiredMm = BuriedEngine.MinCover(buried, network);
            if (outcome.CoverMm is double cover && outcome.CoverRequiredMm is double required) outcome.CoverOk = cover >= required;
        }
        var replaced = plan.Replaced.ToHashSet();
        foreach (RawClash r in plan.Clashes.Where(r => Counts(test, r)))
        {
            if (IsNew(r.A) == IsNew(r.B)) continue;           // between the new pieces, where the fittings will be
            ElementInfo other = IsNew(r.A) ? r.B : r.A;
            if (other.Document.Length == 0 && (other.Id == request.Id || replaced.Contains(other.Id))) continue; // the pieces themselves, not cut yet in the trial
            if (!outcome.Hits.Any(h => h.Id == other.Id && string.Equals(h.Document, other.Document, StringComparison.OrdinalIgnoreCase)))
                outcome.Hits.Add(other);
        }
        var obstacles = request.MoreObstacles.Append(request.Obstacle).ToList();
        outcome.ObstacleCleared = !outcome.Hits.Any(h => obstacles.Any(o => h.Id == o.Id && string.Equals(h.Document, o.Document, StringComparison.OrdinalIgnoreCase)));
        return outcome;
    }

    /// <summary>Builds the jump after showing the person at the model what it does.</summary>
    public BypassOutcome ApplyBypass(string testName, long id, ElementRef obstacle, double dxMm, double dyMm, double dzMm, double? marginMm = null, double? angleDeg = null,
                                     IReadOnlyList<ElementRef>? moreObstacles = null, string? direction = null, double? clearanceMm = null)
    {
        Sync();
        (BypassOutcome outcome, BypassRequest request) = BypassTrial(testName, id, obstacle, dxMm, dyMm, dzMm, marginMm, angleDeg, moreObstacles, direction, clearanceMm);
        if (outcome.Edit?.Blocked() is string blocked) throw new InvalidOperationException(blocked);
        Decision decision = _approver.ConfirmBypass(outcome);
        outcome.UserDecision = decision.ToString();
        if (decision == Decision.Approved)
        {
            outcome.Built = _source.Bypass(request);
            outcome.Applied = true;
            BypassResult b = outcome.Built;
            string over = string.Join(", ", new[] { obstacle }.Concat(moreObstacles ?? Array.Empty<ElementRef>()).Select(o => o.Document.Length == 0 ? o.Id.ToString() : $"{o.Document}:{o.Id}"));
            outcome.Record = Record("bypass", $"Scavallo dell'elemento {id} sopra {over}: {b.Segments.Count} tratti e {b.Fittings.Count} raccordi nuovi",
                new[] { id }.Concat(b.Carried), b.Segments.Concat(b.Fittings), b.Removed, b.Undo);
        }
        return outcome;
    }

    // ---- changing type or size ----------------------------------------

    /// <summary>More elements than this are not changed in one go.</summary>
    public const int MaxReplaced = 500;

    public List<TypeInfo> ListTypes(string category, string? nameContains = null)
    {
        if (string.IsNullOrWhiteSpace(category)) throw new ArgumentException("Give the category, by name or code (see describe_model).");
        return _source.ListTypes(category.Trim(), string.IsNullOrWhiteSpace(nameContains) ? null : nameContains.Trim());
    }

    /// <summary>What changing the type or the size would do. Nothing changes in the model.</summary>
    public ReplaceOutcome TryReplace(ReplaceRequest request, string? testName = null)
    {
        Sync();
        return ReplaceTrial(request, testName);
    }

    ReplaceOutcome ReplaceTrial(ReplaceRequest request, string? testName)
    {
        request.Ids = request.Ids.Where(id => id > 0).Distinct().ToList();
        if (request.Ids.Count == 0 && request.SameTypeAs is null) throw new ArgumentException("Give the ids of the elements, or sameTypeAs with the id of one element to change all those of its type.");
        if (request.Ids.Count > 0 && request.SameTypeAs is not null) throw new ArgumentException("Give either ids or sameTypeAs, not both.");
        if (request.TypeId is null && !request.ChangesSize) throw new ArgumentException("Say what to change: typeId (see list_types), or a size (widthMm, heightMm, diameterMm).");
        if (request.WidthMm <= 0 || request.HeightMm <= 0 || request.DiameterMm <= 0) throw new ArgumentException("A size must be more than zero.");
        if (request.DiameterMm is not null && (request.WidthMm is not null || request.HeightMm is not null)) throw new ArgumentException("Give a diameter, or width and height, not both.");
        if (request.Ids.Count > MaxReplaced) throw new ArgumentException($"More than {MaxReplaced} elements: change them in smaller groups, for example one level at a time.");

        TestDefinition? test = null;
        var options = new SearchOptions();
        lock (_lock)
        {
            if (!string.IsNullOrWhiteSpace(testName)) test = Find(testName) ?? throw new KeyNotFoundException($"No test named '{testName}'.");
            options.Exclusions = _data.Exclusions.Where(x => x.State == RuleState.Approved).ToList();
        }
        ReplacePlan plan = _source.TryReplace(request, test, options, MaxReplaced);
        EditStatus edit = _source.EditState(plan.Touched.Select(t => new ElementRef("", t)).ToList());

        var outcome = new ReplaceOutcome
        {
            Count = plan.Elements.Count, Elements = plan.Elements, Category = plan.Category, FromTypes = plan.FromTypes, ToType = plan.ToType,
            NewFamily = plan.NewFamily, Reconnect = plan.Reconnect.Count > 0 ? plan.Reconnect : null,
            WidthMm = request.WidthMm, HeightMm = request.HeightMm, DiameterMm = request.DiameterMm,
            Fittings = plan.Fittings.Count > 0 ? plan.Fittings : null, Tried = plan.Tried,
            Lost = plan.Lost.Count > 0 ? plan.Lost : null, Disconnected = plan.Disconnected.Count > 0 ? plan.Disconnected : null,
            Warnings = plan.Warnings.Count > 0 ? plan.Warnings : null,
            Edit = edit.Shared ? edit : null,
        };
        if (test is not null && plan.Tried)
            lock (_lock)
            {
                HashSet<long> changed = plan.Elements.Concat(plan.Fittings).ToHashSet();
                bool Is(ElementInfo e) => e.Document.Length == 0 && changed.Contains(e.Id);
                HashSet<string> current = _data.Clashes.Where(c => c.Test == test.Name && c.Status != ClashStatus.Resolved && (Is(c.A) || Is(c.B)))
                                               .Select(c => c.Key).ToHashSet();
                var still = new HashSet<string>();
                foreach (RawClash r in plan.Clashes.Where(r => Counts(test, r)))
                {
                    if (Is(r.A) && Is(r.B)) continue; // between the elements changed together, where they are joined
                    string key = Clash.MakeKey(test.Name, r.A, r.B);
                    if (current.Contains(key)) still.Add(key);
                    else outcome.Created.Add(r);
                }
                outcome.Remaining = still.Count;
                outcome.Resolved = current.Where(k => !still.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            }
        return outcome;
    }

    /// <summary>Changes the type or the size after showing the person at the model what the change does.</summary>
    public ReplaceOutcome ApplyReplace(ReplaceRequest request, string? testName = null)
    {
        Sync();
        ReplaceOutcome outcome = ReplaceTrial(request, testName);
        if (outcome.Edit?.Blocked() is string blocked) throw new InvalidOperationException(blocked);
        Decision decision = _approver.ConfirmReplace(outcome);
        outcome.UserDecision = decision.ToString();
        if (decision == Decision.Approved)
        {
            outcome.Built = _source.Replace(request, MaxReplaced);
            outcome.Applied = outcome.Built.Changed.Count > 0;
            if (outcome.Applied)
            {
                string what = outcome.ToType is TypeInfo to ? "nel tipo " + to.Label() : "nella misura " + Size(request);
                List<long> made = outcome.Built.NewIds.Select(s => long.TryParse(s.Split('→').Last().Trim(), out long n) ? n : 0).Where(n => n > 0).ToList();
                outcome.Record = Record("replace", $"Cambiati {outcome.Built.Changed.Count} elementi {what}",
                    outcome.NewFamily ? Array.Empty<long>() : outcome.Built.Changed, made, outcome.NewFamily ? outcome.Built.Changed : null, outcome.Built.Undo);
            }
        }
        return outcome;
    }

    // ---- writing a parameter on many elements -----------------------

    static SetParameterRequest Checked(SetParameterRequest request)
    {
        request.Ids = request.Ids.Where(id => id > 0).Distinct().ToList();
        if (request.Ids.Count == 0 && request.SameTypeAs is null) throw new ArgumentException("Give the ids of the elements, or sameTypeAs with the id of one element to change all those of its type.");
        if (request.Ids.Count > 0 && request.SameTypeAs is not null) throw new ArgumentException("Give either ids or sameTypeAs, not both.");
        if (string.IsNullOrWhiteSpace(request.Name)) throw new ArgumentException("Give the name of the parameter.");
        if (request.Ids.Count > MaxReplaced) throw new ArgumentException($"More than {MaxReplaced} elements: change them in smaller groups.");
        request.Name = request.Name.Trim();
        request.Value ??= "";
        return request;
    }

    /// <summary>What writing the value would do. Nothing changes in the model.</summary>
    public ParameterOutcome TrySetParameter(SetParameterRequest request)
    {
        Sync();
        return ParameterTrial(Checked(request));
    }

    ParameterOutcome ParameterTrial(SetParameterRequest request)
    {
        ParameterPlan plan = _source.TrySetParameter(request, MaxReplaced);
        EditStatus edit = plan.ToChange.Count == 0 ? new EditStatus() : _source.EditState(plan.ToChange.Select(id => new ElementRef("", id)).ToList());
        return new ParameterOutcome { Name = request.Name, Value = request.Value, Plan = plan, Edit = edit.Shared ? edit : null };
    }

    /// <summary>Writes the value after the person at the model agrees.</summary>
    public ParameterOutcome ApplySetParameter(SetParameterRequest request)
    {
        Sync();
        ParameterOutcome outcome = ParameterTrial(Checked(request));
        if (outcome.Plan.ToChange.Count == 0) throw new InvalidOperationException("No element would change: they already have that value, or they do not have the parameter, or it cannot be written.");
        if (outcome.Edit?.Blocked() is string blocked) throw new InvalidOperationException(blocked);
        Decision decision = _approver.ConfirmParameter(outcome);
        outcome.UserDecision = decision.ToString();
        if (decision == Decision.Approved)
        {
            outcome.Done = _source.SetParameter(request, MaxReplaced);
            outcome.Applied = outcome.Done.Changed.Count > 0;
            if (outcome.Applied)
                outcome.Record = Record("parameter", $"Scritto «{request.Name}» = «{request.Value}» su {outcome.Done.Changed.Count} elementi",
                    outcome.Done.Changed, null, null, outcome.Done.Undo);
        }
        return outcome;
    }

    // ---- history and undo -------------------------------------------

    /// <summary>The history keeps the last changes only: older ones go.</summary>
    public const int MaxHistory = 1000;

    static string Mm(double dx, double dy, double dz) =>
        string.Join(", ", new[] { ("x", dx), ("y", dy), ("z", dz) }.Where(p => p.Item2 != 0).Select(p => $"{p.Item1} {p.Item2.ToString("0.#", CultureInfo.InvariantCulture)} mm"));

    static string Size(ReplaceRequest r) => r.DiameterMm is double d ? $"Ø {d:0} mm" : $"{r.WidthMm:0} x {r.HeightMm:0} mm".Replace(" x  mm", " mm");

    /// <summary>Writes a change in the history and gives its number.</summary>
    int Record(string kind, string summary, IEnumerable<long>? changed, IEnumerable<long>? created, IEnumerable<long>? deleted, UndoData? undo, int? undoOf = null)
    {
        lock (_lock)
        {
            var record = new ChangeRecord
            {
                Number = _data.NextChangeNumber++, Kind = kind, Summary = summary, By = _approver.UserName, At = Clock(),
                Changed = changed?.Distinct().ToList() ?? new(), Created = created?.Distinct().ToList() ?? new(), Deleted = deleted?.Distinct().ToList() ?? new(),
                Undo = undo, UndoOf = undoOf,
            };
            _data.History.Add(record);
            if (_data.History.Count > MaxHistory) _data.History.RemoveRange(0, _data.History.Count - MaxHistory);
            Save();
            Log.Write($"storico {record.Number}: {HistoryText.KindName(kind)}, {summary}");
            return record.Number;
        }
    }

    /// <summary>The changes made through the register, the newest first, optionally from a date, of one kind or on one element.</summary>
    public List<ChangeRecord> ListHistory(DateTime? since = null, string? kind = null, long? element = null, int limit = 50)
    {
        Sync();
        lock (_lock)
            return _data.History.Where(r => (since is null || r.At >= since) && (kind is null || r.Kind == kind) &&
                                            (element is null || r.Changed.Contains(element.Value) || r.Created.Contains(element.Value) || r.Deleted.Contains(element.Value)))
                                .OrderByDescending(r => r.Number).Take(Math.Clamp(limit, 1, 500)).ToList();
    }

    /// <summary>The last change not yet undone: the only one that can be undone, so that undoing goes back step by step.</summary>
    ChangeRecord? LastUndoable() => _data.History.LastOrDefault(r => r.Kind != "undo" && !r.Undone);

    /// <summary>Every element a change touched, and those its undo needs.</summary>
    static HashSet<long> ElementsOf(ChangeRecord r) =>
        r.Changed.Concat(r.Created).Concat(r.Deleted).Concat(r.Undo?.Needed() ?? Array.Empty<long>()).ToHashSet();

    /// <summary>
    /// The changes made after the given one that are still in place: those undone, and their undos, cancel out.
    /// </summary>
    List<ChangeRecord> LaterInPlace(int number)
    {
        HashSet<int> undone = _data.History.Where(r => r.Number > number && r.Kind != "undo" && r.Undone).Select(r => r.Number).ToHashSet();
        return _data.History.Where(r => r.Number > number && !undone.Contains(r.Number) && !(r.Kind == "undo" && r.UndoOf is int of && undone.Contains(of))).ToList();
    }

    /// <summary>What undoing a change would do: the last one, or the one with this number. Nothing changes in the model.</summary>
    public UndoOutcome TryUndo(int? number = null)
    {
        Sync();
        ChangeRecord? last;
        List<ChangeRecord> later = new();
        lock (_lock)
        {
            last = number is int wanted ? _data.History.FirstOrDefault(r => r.Number == wanted) : LastUndoable();
            if (last is not null) later = LaterInPlace(last.Number);
        }
        var outcome = new UndoOutcome { Change = last };
        if (last is null)
        {
            outcome.Refused = number is null ? "There is no change made through the register to undo." : $"There is no change number {number} in the history.";
            return outcome;
        }
        if (last.Kind == "undo") { outcome.Refused = $"Change {last.Number} is itself an undo: to put it back, do the change again."; return outcome; }
        if (last.Undone) { outcome.Refused = $"Change {last.Number} was already undone by {last.UndoneBy}."; return outcome; }
        if (last.Undo is null)
        {
            outcome.Refused = "This change cannot be undone by the register: use Undo in Revit, or put it back by hand.";
            return outcome;
        }
        outcome.Check = _source.CheckUndo(last.Undo);
        // An older change can go back only if nothing done after it still holds the same elements.
        HashSet<long> mine = ElementsOf(last);
        mine.UnionWith(outcome.Check.Touched);
        var clashing = later.Select(r => (r.Number, Shared: ElementsOf(r).Intersect(mine).ToList())).Where(x => x.Shared.Count > 0).ToList();
        if (clashing.Count > 0)
            outcome.Refused = $"Changes {string.Join(", ", clashing.Select(x => x.Number))} were made after and touched the same elements " +
                              $"({HistoryText.Ids(clashing.SelectMany(x => x.Shared).Distinct())}): undo those first, from the last, or put it back by hand.";
        else if (outcome.Check.Missing.Count > 0)
            outcome.Refused = $"Elements {HistoryText.Ids(outcome.Check.Missing)} are no longer in the model: they were changed after. Put it back by hand.";
        else
        {
            EditStatus edit = _source.EditState(outcome.Check.Touched.Select(id => new ElementRef("", id)).ToList());
            outcome.Edit = edit.Shared ? edit : null;
        }
        return outcome;
    }

    /// <summary>Undoes the last change after the person at the model agrees, and writes the undo in the history.</summary>
    public UndoOutcome ApplyUndo(int? number = null)
    {
        UndoOutcome outcome = TryUndo(number);
        if (outcome.Refused is not null) return outcome;
        if (outcome.Edit?.Blocked() is string blocked) throw new InvalidOperationException(blocked);
        ChangeRecord change = outcome.Change!;
        Decision decision = _approver.ConfirmUndo(outcome);
        outcome.UserDecision = decision.ToString();
        if (decision != Decision.Approved) return outcome;

        outcome.Done = _source.Undo(change.Undo!);
        outcome.Applied = true;
        lock (_lock)
        {
            change.Undone = true;
            change.UndoneBy = _approver.UserName;
            change.UndoneAt = Clock();
        }
        List<long> made = outcome.Done.NewIds.Select(s => long.TryParse(s.Split('→').Last().Trim(), out long id) ? id : 0).Where(id => id > 0).ToList();
        outcome.Record = Record("undo", $"Annullata la modifica {change.Number}: {change.Summary}", outcome.Done.Restored, made, outcome.Done.Removed, null, change.Number);
        return outcome;
    }

    // ---- old views of groups ------------------------------------------

    public const string GroupViewPrefix = "Clash-MCP - ";

    /// <summary>The saved views of groups that have no open clash any more.</summary>
    public List<string> OldViews()
    {
        Sync();
        List<string> current;
        lock (_lock)
        {
            // Every group with open clashes, of any size: its view, if saved, stays.
            List<(string Test, string Group, List<Clash> Clashes)> all = _data.Clashes.Where(c => c.Status is ClashStatus.New or ClashStatus.Active)
                .GroupBy(c => (c.Test, c.Group)).Select(g => (g.Key.Test, g.Key.Group, g.ToList())).ToList();
            current = ViewNames(all).Concat(all.Select(g => Palette.ViewName(GroupLabel(g.Group, g.Clashes)))).ToList();
        }
        var keep = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);
        return _source.ListViews(GroupViewPrefix).Where(n => !keep.Contains(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Deletes saved views of solved groups after the person at the model agrees.</summary>
    public (List<string> Asked, string Decision, List<string> Deleted) DeleteOldViews(IReadOnlyList<string>? names)
    {
        List<string> old = OldViews();
        List<string> asked = names is { Count: > 0 }
            ? old.Where(o => names.Any(n => string.Equals(n.Trim(), o, StringComparison.OrdinalIgnoreCase))).ToList()
            : old;
        if (names is { Count: > 0 } && asked.Count < names.Count)
        {
            List<string> refused = names.Where(n => !old.Any(o => string.Equals(n.Trim(), o, StringComparison.OrdinalIgnoreCase))).ToList();
            throw new ArgumentException($"Not views of solved groups, so they are not deleted: {string.Join(", ", refused)}. See list_old_views.");
        }
        if (asked.Count == 0) throw new InvalidOperationException("There is no view of a solved group to delete.");
        Decision decision = _approver.ConfirmDeleteViews(asked);
        if (decision != Decision.Approved) return (asked, decision.ToString(), new());
        List<string> deleted = _source.DeleteViews(asked);
        if (deleted.Count > 0)
            Record("views", $"Cancellate {deleted.Count} viste di gruppi risolti: {string.Join(", ", deleted.Take(5))}{(deleted.Count > 5 ? "…" : "")}", null, null, null, null);
        return (asked, decision.ToString(), deleted);
    }

    // ---- the names of the studio's parameters -----------------------

    public StudioNames GetParameterNames()
    {
        lock (_lock) return _names;
    }

    /// <summary>Saves the names after the person at the model agrees. They hold for every model on this computer.</summary>
    public (StudioNames Names, string Decision, bool Saved) SetParameterNames(StudioNames names)
    {
        List<string> errors = names.Validate();
        if (errors.Count > 0) throw new ArgumentException(string.Join("; ", errors));
        StudioNames clean = names.Trimmed();
        Decision decision = _approver.ConfirmParameterNames(clean);
        if (decision != Decision.Approved) return (clean, decision.ToString(), false);
        clean.ApprovedBy = _approver.UserName;
        clean.ApprovedAt = Clock();
        lock (_lock)
        {
            clean.Save(_namesPath);
            _names = clean;
            StudioNames.Current = clean;
        }
        Log.Write("nomi dei parametri dello studio aggiornati");
        return (clean, decision.ToString(), true);
    }

    // ---- reporting a problem -------------------------------------------

    /// <summary>
    /// A text to paste in the chat with the person who follows the tool: version, model, what the
    /// user did and saw, the ids, the last lines of the diary. Also saved as a file.
    /// </summary>
    public (string Path, string Text) ReportProblem(string what, string? expected, string? happened, IReadOnlyList<long> ids, string? request)
    {
        if (string.IsNullOrWhiteSpace(what)) throw new ArgumentException("Say what the user was doing.");
        string model;
        try
        {
            Sync();
            model = _source.GetModel().Title;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or KeyNotFoundException)
        {
            model = "(nessun modello raggiungibile: " + e.Message + ")";
        }
        DateTime now = Clock();
        var t = new StringBuilder();
        t.AppendLine("SEGNALAZIONE CLASH-MCP");
        t.AppendLine($"Data: {now:dd/MM/yyyy HH:mm}");
        t.AppendLine($"Versione: {BuildInfo.Version}");
        if (Log.LastLine("avviato in Revit") is string start) t.AppendLine("Avvio: " + start);
        t.AppendLine($"Modello: {model}");
        t.AppendLine($"Utente: {_approver.UserName}");
        t.AppendLine();
        t.AppendLine("Cosa stavo facendo: " + what.Trim());
        if (!string.IsNullOrWhiteSpace(expected)) t.AppendLine("Cosa mi aspettavo: " + expected.Trim());
        if (!string.IsNullOrWhiteSpace(happened)) t.AppendLine("Cosa è successo: " + happened.Trim());
        if (ids.Count > 0) t.AppendLine("ID coinvolti: " + string.Join(", ", ids.Distinct()));
        if (!string.IsNullOrWhiteSpace(request)) t.AppendLine("Operazione chiesta: " + request.Trim());
        List<string> diary = Log.Tail(40);
        if (diary.Count > 0)
        {
            t.AppendLine();
            t.AppendLine("Ultime righe del diario:");
            foreach (string line in diary) t.AppendLine("  " + line);
        }
        string path;
        lock (_lock)
        {
            string name = $"segnalazione-{now:yyyyMMdd-HHmm}";
            if (_path is not null) path = ExportPath(name, ".txt");
            else
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Clash-MCP", "segnalazioni");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, name + ".txt");
            }
        }
        File.WriteAllText(path, t.ToString(), new global::System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Log.Write("segnalazione preparata");
        return (path, t.ToString());
    }

    // ---- buried networks ----------------------------------------------

    /// <summary>The findings on buried networks are filed in the register under this test.</summary>
    public const string BuriedTest = "interrati";

    public BuriedSettings? GetBuriedSettings()
    {
        Sync();
        lock (_lock) return _data.Buried;
    }

    /// <summary>Saves the limits for buried networks, if the person at the model agrees with them.</summary>
    public (BuriedSettings Settings, string Decision, bool Saved) SetBuriedSettings(BuriedSettings settings)
    {
        List<string> errors = settings.Validate();
        if (errors.Count > 0) throw new ArgumentException("The settings are not valid: " + string.Join("; ", errors) + ".");
        Sync();
        Decision decision = _approver.ConfirmBuriedSettings(settings);
        if (decision != Decision.Approved) return (settings, decision.ToString(), false);
        settings.ApprovedBy = _approver.UserName;
        settings.ApprovedAt = DateTime.UtcNow;
        lock (_lock)
        {
            _data.Buried = settings;
            Save();
        }
        return (settings, decision.ToString(), true);
    }

    /// <summary>
    /// Checks the buried networks against the approved limits and files what is out of them in the
    /// register, under the test of the buried networks: there each finding has a state, a severity,
    /// a note and an assignee like any clash, and is closed by itself when it is no longer found.
    /// Nothing changes in the model.
    /// </summary>
    public BuriedReport CheckBuried(string? kind = null, int limit = 50)
    {
        Sync();
        BuriedSettings settings;
        lock (_lock)
            settings = _data.Buried ?? throw new InvalidOperationException(
                "No limits are set for buried networks. Ask the user which categories are buried, how the networks are told apart, and the limits they want checked (distances, depth, slopes, stretches between chambers); then save them with set_buried_settings. Do not propose values yourself.");
        BuriedModel model = _source.ReadBuried(settings);
        var report = new BuriedReport
        {
            At = DateTime.UtcNow, Runs = model.Runs.Count, Chambers = model.Chambers.Count, Test = BuriedTest,
            Networks = model.Runs.Select(r => r.Network).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList(),
            Warnings = model.Warnings.ToList(),
        };
        List<BuriedFinding> findings = BuriedEngine.Check(model, settings, report.Skipped);
        if (model.Runs.Count == 0)
            report.Warnings.Add("No buried piece was found with these settings: check the categories and the filter.");
        int noGround = settings.MinCoverMm.Count == 0 ? 0 : model.Runs.Count(r => r.CoverMm is null);
        if (noGround > 0)
            report.Warnings.Add($"{noGround} pieces have no ground above them in the model, so their depth could not be measured.");
        if ((settings.MaxPullLengthM is not null || settings.MaxBends is not null) && model.Chambers.Count == 0)
            report.Warnings.Add("No chamber was found: stretches were measured from end to end of each line.");

        lock (_lock)
        {
            TestDefinition? test = Find(BuriedTest);
            if (test is null) _data.Tests.Add(test = new TestDefinition { Name = BuriedTest });
            test.Kind = "buried";
            test.CategoriesA = settings.Categories.ToList();
            test.CategoriesB = settings.Categories.ToList();
            test.Level = settings.Level;
            test.IncludeLinks = settings.IncludeLinks;
            test.MinVolumeCm3 = 0;
            var found = new SearchResult
            {
                Clashes = findings.Select(f => new RawClash
                {
                    A = f.First, B = f.Last, X = f.X, Y = f.Y, Z = f.Z,
                    Finding = new FindingInfo { Kind = f.Kind, Measured = f.Measured, Required = f.Required, Unit = f.Unit, LengthM = f.LengthM },
                }).ToList(),
            };
            RunSummary summary = Merge(test, found);
            Dictionary<string, Clash> filed = _data.Clashes.Where(c => c.Test == test.Name).ToDictionary(c => c.Key);
            foreach (BuriedFinding f in findings)
            {
                // From here on the finding is known by the key it has in the register.
                f.Key = Clash.MakeKey(test.Name + "/" + f.Kind, f.First, f.Last);
                if (!filed.TryGetValue(f.Key, out Clash? clash)) continue;
                f.New = clash.Status == ClashStatus.New;
                f.Status = clash.Status.ToString();
                f.Severity = clash.Severity.ToString();
            }
            report.New = summary.New;
            report.Gone = summary.Resolved;
            report.Reopened = summary.Reopened;
            Save();
        }
        report.Total = findings.Count;
        report.ByKind = findings.GroupBy(f => f.Kind).ToDictionary(g => g.Key, g => g.Count());
        report.Findings = findings.Where(f => kind is null || f.Kind == kind).Take(Math.Clamp(limit, 1, 500)).ToList();
        return report;
    }

    // ---- openings ------------------------------------------------------

    /// <summary>The holes to ask for: the open crossings of structure, slabs and walls, by the element crossed.</summary>
    public OpeningList ListOpenings(string? testName = null, double? marginMm = null, double? mergeWithinMm = null)
    {
        if (marginMm < 0) throw new ArgumentException("marginMm cannot be negative.");
        if (mergeWithinMm <= 0) throw new ArgumentException("mergeWithinMm must be more than zero.");
        Sync();
        lock (_lock)
        {
            string? test = testName is null ? null : (Find(testName) ?? throw new KeyNotFoundException($"No test named '{testName}'.")).Name;
            return Openings.From(_data.Clashes.Where(c => test is null || c.Test == test), marginMm, mergeWithinMm);
        }
    }

    public (string Path, int Rows) ExportOpenings(string fileName, string? testName = null, double? marginMm = null, double? mergeWithinMm = null)
    {
        OpeningList list = ListOpenings(testName, marginMm, mergeWithinMm);
        lock (_lock)
        {
            string path = ExportPath(fileName, ".csv");
            var sb = new StringBuilder();
            sb.AppendLine("hostKind;hostId;hostCategory;hostName;hostDocument;hostLevel;xM;yM;zM;throughId;throughCategory;throughName;throughSystem;throughDocument;shape;sizeMm;widthMm;heightMm;openingMm;openingWidthMm;openingHeightMm;severity;status;assignee;key;hostFireRating;slot;slotLengthMm;slotWidthMm");
            int rows = 0;
            foreach (OpeningGroup g in list.Groups)
                foreach (Opening o in g.Openings)
                {
                    sb.AppendJoin(';', new[]
                    {
                        g.HostKind, g.Host.Id.ToString(), g.Host.Category, g.Host.Name, g.Host.Document, g.Host.Level,
                        Number(o.X), Number(o.Y), Number(o.Z),
                        o.Through.Id.ToString(), o.Through.Category, o.Through.Name, o.Through.System, o.Through.Document,
                        o.Shape, Number(o.SizeMm), Number(o.WidthMm), Number(o.HeightMm), Number(o.OpeningMm), Number(o.OpeningWidthMm), Number(o.OpeningHeightMm),
                        o.Severity.ToString(), o.Status.ToString(), o.Assignee, o.Key, g.Host.FireRating,
                        o.Slot?.ToString(), Number(g.Slots?.FirstOrDefault(x => x.Number == o.Slot)?.LengthMm), Number(g.Slots?.FirstOrDefault(x => x.Number == o.Slot)?.WidthMm),
                    }.Select(Cell));
                    sb.AppendLine();
                    rows++;
                }
            File.WriteAllText(path, sb.ToString(), new global::System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return (path, rows);
        }

        static string? Number(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture);
        static string Cell(string? s)
        {
            s ??= "";
            // A leading = + - @ would be read as a formula by a spreadsheet.
            if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
            return s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }

    // ---- report for the meeting ----------------------------------------

    /// <summary>Each picture moves the view of the model once: more than these are not taken.</summary>
    public const int MaxReportPictures = 24, MaxClashPictures = 16;

    /// <summary>
    /// The main groups of the open clashes, the same for the report and for the saved views: the ones that
    /// are not negligible, the worst first and then the largest.
    /// </summary>
    List<(string Test, string Group, List<Clash> Clashes)> MainGroups(string? test, int max) =>
        _data.Clashes.Where(c => c.Status is ClashStatus.New or ClashStatus.Active && c.Severity != Severity.Negligible && (test is null || c.Test == test))
             .GroupBy(c => (c.Test, c.Group))
             .OrderByDescending(g => g.Max(c => c.Severity)).ThenByDescending(g => g.Count()).ThenBy(g => g.Key.Group, StringComparer.Ordinal)
             .Take(max).Select(g => (g.Key.Test, g.Key.Group, g.ToList())).ToList();

    static string GroupLabel(string group, List<Clash> clashes)
    {
        Clash first = clashes[0];
        return (GroupId(first.A) == group ? first.A : first.B).Label();
    }

    /// <summary>The name of the saved view of each group; when two groups of different tests share an element, the test tells them apart.</summary>
    static List<string> ViewNames(List<(string Test, string Group, List<Clash> Clashes)> groups)
    {
        List<string> names = groups.Select(g => Palette.ViewName(GroupLabel(g.Group, g.Clashes))).ToList();
        for (int i = 0; i < names.Count; i++)
            if (names.Count(n => string.Equals(n, names[i], StringComparison.OrdinalIgnoreCase)) > 1)
                names[i] = Palette.ViewName(GroupLabel(groups[i].Group, groups[i].Clashes) + " - " + groups[i].Test);
        return names;
    }

    /// <summary>
    /// Writes the report for a coordination meeting, as PDF or as one HTML page: the model of reference,
    /// the numbers, what changed, what has to be decided with a short picture of each clash, the main
    /// groups with their pictures and their saved views, the openings and the buried networks.
    /// </summary>
    public (string Path, int Groups, int Pictures, int Views) ExportReport(string fileName, string? title = null, DateTime? since = null, bool snapshots = false,
                                                                          string format = "pdf", bool saveViews = false)
    {
        format = (format ?? "pdf").Trim().ToLowerInvariant();
        if (format is not ("pdf" or "html")) throw new ArgumentException("The format is pdf or html.");
        ChangeReport? changes;
        try { changes = ChangesSince(since, null); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException) { changes = null; }
        OpeningList openings = ListOpenings();
        string model = _source.GetModel().Title;

        string path;
        ReportData data;
        var shots = new List<(ReportGroup Group, List<ElementRef> Elements)>();
        var clashShots = new List<(Clash Clash, List<ElementRef> Elements)>();
        var views = new List<(ReportGroup Group, GroupView View)>();
        lock (_lock)
        {
            path = ExportPath(fileName, "." + format);
            List<Clash> open = _data.Clashes.Where(c => c.Status is ClashStatus.New or ClashStatus.Active).ToList();
            data = new ReportData
            {
                Title = string.IsNullOrWhiteSpace(title) ? "Verbale di coordinamento" : title.Trim(),
                Model = model, Author = _approver.UserName, At = Clock(),
                Open = BySeverity(open), Accepted = _data.Clashes.Count(c => c.Status == ClashStatus.Approved),
                Changes = changes, Openings = openings,
                Buried = open.Where(c => c.Finding is not null).GroupBy(c => c.Finding!.Kind).ToDictionary(g => g.Key, g => g.Count()),
            };
            foreach (TestDefinition t in _data.Tests)
            {
                List<Clash> mine = open.Where(c => c.Test == t.Name).ToList();
                data.Tests.Add(new ReportTest { Name = t.Name, LastRun = t.LastRun, Open = mine.Count, BySeverity = BySeverity(mine) });
            }
            List<Clash> heavy = open.Where(c => c.Severity >= Severity.Major).OrderByDescending(c => c.Severity).ThenBy(c => c.FirstSeen).ToList();
            data.ToDecideTotal = heavy.Count;
            data.ToDecide = heavy.Take(40).ToList();
            if (snapshots)
                clashShots.AddRange(data.ToDecide.Take(MaxClashPictures).Select(k => (k, Elements(new[] { k }))));
            data.Links = open.SelectMany(k => new[] { k.A.Document, k.B.Document }).Where(m => m.Length > 0)
                             .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToList();
            DateTime from = changes?.Since ?? Clock().AddDays(-7);
            List<ChangeRecord> period = _data.History.Where(r => r.At >= from).OrderByDescending(r => r.Number).ToList();
            data.HistoryTotal = period.Count;
            data.History = period.Take(20).ToList();
            data.Waiting.AddRange(_data.Rules.Where(r => r.State == RuleState.Proposed).Select(r => $"Regola «{r.Name}»: {r.Reason}"));
            data.Waiting.AddRange(_data.Exclusions.Where(x => x.State == RuleState.Proposed).Select(x => $"Esclusione di geometria {x.Id}: {x.Reason}"));
            List<(string Test, string Group, List<Clash> Clashes)> main = MainGroups(null, 15);
            List<string> names = ViewNames(main);
            for (int i = 0; i < main.Count; i++)
            {
                (string test, string key, List<Clash> g) = main[i];
                var group = new ReportGroup
                {
                    Key = key, Test = test, Count = g.Count, Worst = g.Max(c => c.Severity),
                    Label = GroupLabel(key, g),
                    Level = g[0].Level(), Assignee = g.Select(c => c.Assignee).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)),
                    Models = g.SelectMany(c => new[] { c.A, c.B }).Select(e => ReportWriter.ModelOf(e, model))
                              .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m == model ? 0 : 1).ThenBy(m => m, StringComparer.OrdinalIgnoreCase).ToList(),
                };
                data.Groups.Add(group);
                if (snapshots && clashShots.Count + shots.Count < MaxReportPictures) shots.Add((group, Elements(g)));
                if (saveViews) views.Add((group, new GroupView { Name = names[i], Elements = Elements(g) }));
            }
        }
        // Views and pictures are made outside the lock: each one waits for the modelling program.
        int saved = 0;
        if (views.Count > 0)
        {
            List<GroupViewResult> made = _source.SaveViews(views.Select(v => v.View).ToList());
            foreach ((ReportGroup group, GroupView view) in views)
                if (made.FirstOrDefault(m => m.Name == view.Name) is { Outcome: "created" or "updated" })
                {
                    group.View = view.Name;
                    saved++;
                }
        }
        int pictures = 0;
        foreach ((Clash clash, List<ElementRef> elements) in clashShots)
        {
            ViewImage? picture;
            try { picture = _source.Show(elements, true, ImageKind.Jpeg); }
            catch (InvalidOperationException) { picture = null; }
            if (picture is null) continue;
            data.Pictures[clash.Key] = picture.Data;
            pictures++;
        }
        foreach ((ReportGroup group, List<ElementRef> elements) in shots)
        {
            ViewImage? picture;
            try { picture = _source.Show(elements, true, ImageKind.Jpeg); }
            catch (InvalidOperationException) { picture = null; } // the elements are gone: the group goes out without picture
            if (picture is null) continue;
            group.Picture = picture.Data;
            pictures++;
        }
        if (format == "pdf") File.WriteAllBytes(path, ReportPdf.Write(data));
        else File.WriteAllText(path, ReportWriter.Html(data), new global::System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return (path, data.Groups.Count, pictures, saved);
    }

    // ---- colours and saved views ----------------------------------------

    /// <summary>
    /// Colours the elements of the open clashes in the 3D view of the register, by the worst severity or
    /// by the status of their clashes, and remembers it so that each run colours the view again.
    /// "none" takes the colours away. Accepted clashes count only when colouring by status.
    /// </summary>
    public (ColorResult Result, string By, string? Test) ColorView(string by, string? test)
    {
        by = (by ?? "").Trim().ToLowerInvariant();
        if (by is not ("severity" or "status" or "none")) throw new ArgumentException("Colour by severity, by status, or none to take the colours away.");
        Sync();
        List<ElementColor> colors;
        List<ElementRef> previous;
        lock (_lock)
        {
            if (test is not null) test = (Find(test) ?? throw new KeyNotFoundException($"No test named '{test}'.")).Name;
            previous = _data.Colors?.Elements.ToList() ?? new();
            colors = by == "none" ? new() : Colors(by, test);
        }
        ColorResult result = _source.ColorView(colors, previous);
        lock (_lock)
        {
            _data.Colors = by == "none" ? null : new ViewColoring { By = by, Test = test, Elements = colors.Select(c => c.Element).ToList(), At = Clock() };
            Save();
        }
        Log.Write($"colori della vista: per {by}{(test is null ? "" : " del test '" + test + "'")}, {result.Colored} colorati, {result.Linked} collegati, {result.Cleared} rimessi");
        return (result, by, test);
    }

    /// <summary>The colour of each element of the open clashes, by the worst of its clashes.</summary>
    List<ElementColor> Colors(string by, string? test)
    {
        var worst = new Dictionary<ElementRef, (int Rank, (byte R, byte G, byte B) Color)>();
        foreach (Clash c in _data.Clashes.Where(c => (test is null || c.Test == test) &&
                     (c.Status is ClashStatus.New or ClashStatus.Active || (by == "status" && c.Status == ClashStatus.Approved))))
        {
            // By status the clash that needs the most attention wins: new, then active, then accepted.
            (int rank, (byte, byte, byte) color) = by == "severity"
                ? ((int)c.Severity, Palette.Of(c.Severity))
                : (c.Status switch { ClashStatus.New => 3, ClashStatus.Active => 2, _ => 1 }, Palette.Of(c.Status));
            foreach (ElementInfo e in new[] { c.A, c.B })
            {
                var r = new ElementRef(e.Document, e.Id);
                if (!worst.TryGetValue(r, out var had) || had.Rank < rank) worst[r] = (rank, color);
            }
        }
        return worst.Select(p => new ElementColor(p.Key, p.Value.Color.R, p.Value.Color.G, p.Value.Color.B)).ToList();
    }

    /// <summary>After a run, colours the view again with what was asked last. A failure only goes in the diary.</summary>
    void Recolor()
    {
        List<ElementColor> colors;
        List<ElementRef> previous;
        lock (_lock)
        {
            if (_data.Colors is not ViewColoring kept) return;
            previous = kept.Elements.ToList();
            colors = Colors(kept.By, kept.Test);
        }
        try
        {
            ColorResult result = _source.ColorView(colors, previous);
            lock (_lock)
            {
                if (_data.Colors is null) return;
                _data.Colors.Elements = colors.Select(c => c.Element).ToList();
                _data.Colors.At = Clock();
                Save();
            }
            Log.Write($"colori della vista rinnovati dopo il lancio: {result.Colored} colorati, {result.Cleared} rimessi");
        }
        catch (Exception e) when (e is InvalidOperationException or IOException)
        {
            Log.Error("colori della vista dopo il lancio", e);
        }
    }

    /// <summary>
    /// Saves a 3D view in the model for each main group, named as in the report, cut around its elements.
    /// A view with the same name is updated; views are never deleted.
    /// </summary>
    public List<(GroupViewResult View, string Test, string Group, int Clashes)> SaveGroupViews(string? test, int max)
    {
        if (max < 1 || max > 50) throw new ArgumentException("Between 1 and 50 views.");
        Sync();
        List<(string Test, string Group, List<Clash> Clashes)> main;
        List<string> names;
        lock (_lock)
        {
            if (test is not null) test = (Find(test) ?? throw new KeyNotFoundException($"No test named '{test}'.")).Name;
            main = MainGroups(test, max);
            names = ViewNames(main);
        }
        if (main.Count == 0) throw new InvalidOperationException("There are no open clashes that are not negligible: no view to save.");
        List<GroupViewResult> made = _source.SaveViews(main.Select((g, i) => new GroupView { Name = names[i], Elements = Elements(g.Clashes) }).ToList());
        Log.Write($"viste dei gruppi: {made.Count(m => m.Outcome == "created")} nuove, {made.Count(m => m.Outcome == "updated")} aggiornate");
        return main.Select((g, i) => (made.FirstOrDefault(m => m.Name == names[i]) ?? new GroupViewResult { Name = names[i], Outcome = "missing" }, g.Test, g.Group, g.Clashes.Count)).ToList();
    }

    // ---- non-physical geometry -----------------------------------------

    /// <summary>The parts of the geometry of the given categories, each with the exclusion that names it.</summary>
    public List<GeometryPart> DescribeGeometry(IReadOnlyList<string> categories)
    {
        if (categories.Count == 0) throw new ArgumentException("Give at least one category.");
        Sync();
        List<GeometryPart> parts = _source.DescribeGeometry(categories).ToList();
        lock (_lock)
        {
            foreach (GeometryPart part in parts.Where(p => p.PartName().Length > 0))
            {
                GeometryExclusion? x = _data.Exclusions.Where(e => e.State != RuleState.Rejected && e.Covers(part.Category, part.PartName()))
                                            .OrderBy(e => e.State == RuleState.Approved ? 0 : 1).FirstOrDefault();
                part.Exclusion = x?.Id;
                part.ExclusionState = x?.State.ToString();
            }
        }
        return parts.OrderBy(p => p.Category, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.PartName(), StringComparer.OrdinalIgnoreCase).ToList();
    }

    public List<GeometryExclusion> ListExclusions()
    {
        Sync();
        lock (_lock) return _data.Exclusions.ToList();
    }

    /// <summary>Records an exclusion as a proposal. The search ignores it until a person approves it.</summary>
    public GeometryExclusion ProposeExclusion(string? category, string? subcategory, string? parameter, string reason, string proposedBy)
    {
        subcategory = (subcategory ?? "").Trim();
        parameter = string.IsNullOrWhiteSpace(parameter) ? null : parameter.Trim();
        if ((subcategory.Length == 0) == (parameter is null))
            throw new ArgumentException("Give either the subcategory or the yes/no parameter that switches the geometry: the body of an element cannot be excluded.");
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("The reason is required.");
        Sync();
        lock (_lock)
        {
            category = string.IsNullOrWhiteSpace(category) ? null : category.Trim();
            string partName = GeometryPart.NameOf(subcategory, parameter);
            GeometryExclusion? same = _data.Exclusions.FirstOrDefault(e => e.State != RuleState.Rejected &&
                string.Equals(e.PartName(), partName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase));
            if (same is not null) throw new InvalidOperationException($"Exclusion {same.Id} already names this geometry ({same.State}).");
            var exclusion = new GeometryExclusion
            {
                Id = "X" + _data.NextExclusionNumber++,
                Category = category,
                Subcategory = subcategory,
                Parameter = parameter,
                Reason = reason,
                State = RuleState.Proposed,
                ProposedBy = proposedBy,
                CreatedAt = Clock(),
            };
            _data.Exclusions.Add(exclusion);
            Save();
            return exclusion;
        }
    }

    GeometryExclusion ExclusionById(string id) =>
        _data.Exclusions.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"No exclusion with id '{id}'.");

    static bool DueTo(GeometryExclusion x, Clash c) => x.Covers(c.A.Category, c.A.Part) || x.Covers(c.B.Category, c.B.Part);

    /// <summary>
    /// Asks the person at the model to approve an exclusion. On approval the open clashes recorded
    /// on that geometry are removed: they were never clashes. If the bodies clash too, the next run finds them.
    /// </summary>
    public (GeometryExclusion Exclusion, Decision Decision, int Removed) RequestExclusionApproval(string id)
    {
        Sync();
        GeometryExclusion exclusion;
        int affected;
        lock (_lock)
        {
            exclusion = ExclusionById(id);
            if (exclusion.State != RuleState.Proposed) throw new InvalidOperationException($"Exclusion {exclusion.Id} is already {exclusion.State}.");
            affected = _data.Clashes.Count(c => c.Status != ClashStatus.Resolved && DueTo(exclusion, c));
        }
        Decision decision = _approver.ConfirmExclusion(exclusion, affected);
        lock (_lock)
        {
            if (decision == Decision.Later) return (exclusion, decision, 0);
            exclusion.State = decision == Decision.Approved ? RuleState.Approved : RuleState.Rejected;
            exclusion.DecidedBy = _approver.UserName;
            exclusion.DecidedAt = Clock();
            int removed = decision == Decision.Approved ? _data.Clashes.RemoveAll(c => DueTo(exclusion, c)) : 0;
            Save();
            return (exclusion, decision, removed);
        }
    }

    /// <summary>Removes an exclusion that is still a proposal or was rejected.</summary>
    public void WithdrawExclusion(string id)
    {
        Sync();
        lock (_lock)
        {
            GeometryExclusion exclusion = ExclusionById(id);
            if (exclusion.State == RuleState.Approved)
                throw new InvalidOperationException($"Exclusion {exclusion.Id} is approved: only the person at the model can retire it.");
            _data.Exclusions.Remove(exclusion);
            Save();
        }
    }

    /// <summary>Removes an approved exclusion. For the add-in interface, not for the assistant.</summary>
    public void RetireExclusion(string id)
    {
        Sync();
        lock (_lock)
        {
            _data.Exclusions.Remove(ExclusionById(id));
            Save();
        }
    }

    // ---- export ----------------------------------------------------------

    /// <summary>Exports always go to a "clash-export" folder next to the register file.</summary>
    string ExportPath(string fileName, string extension)
    {
        string name = Path.GetFileName(fileName.Replace('\\', '/').TrimEnd('/'));
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        name = Path.GetFileNameWithoutExtension(name).Trim(' ', '.');
        if (name.Length == 0) name = "clashes";
        string dir = Path.Combine(Path.GetDirectoryName(_path!) ?? ".", "clash-export");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name + extension);
    }

    /// <summary>A picture per issue moves the view of the model once for each: more than this is refused.</summary>
    public const int MaxSnapshots = 40;

    public (string Path, int Topics, int Snapshots) ExportBcf(string fileName, ClashFilter filter, bool perGroup, bool snapshots = false)
    {
        Sync();
        string path;
        List<List<Clash>> topics;
        lock (_lock)
        {
            path = ExportPath(fileName, ".bcf");
            topics = BcfWriter.Topics(Select(filter), perGroup);
        }
        // Pictures are taken outside the lock: each one waits for the modelling program.
        var pictures = new Dictionary<int, byte[]>();
        if (snapshots)
        {
            if (topics.Count > MaxSnapshots)
                throw new ArgumentException($"Snapshots are limited to {MaxSnapshots} issues per file and this export has {topics.Count}: narrow the filter, or export without snapshots.");
            for (int i = 0; i < topics.Count; i++)
            {
                ViewImage? picture;
                try { picture = _source.Show(Elements(topics[i]), true, ImageKind.Png); }
                catch (InvalidOperationException) { picture = null; } // the elements are gone: the issue goes out without picture
                if (picture is not null) pictures[i] = picture.Data;
            }
        }
        lock (_lock)
        {
            BcfWriter.Write(path, topics, perGroup, _approver.UserName, Clock(), pictures);
            return (path, topics.Count, pictures.Count);
        }
    }

    public (string Path, int Rows) ExportCsv(string fileName, ClashFilter filter)
    {
        Sync();
        lock (_lock)
        {
            string path = ExportPath(fileName, ".csv");
            List<Clash> rows = Select(filter);
            var sb = new StringBuilder();
            sb.AppendLine("key;test;status;severity;rule;group;level;volumeCm3;verified;aId;aCategory;aName;aSystem;aDocument;bId;bCategory;bName;bSystem;bDocument;note;assignee;firstSeen;lastSeen;finding");
            foreach (Clash c in rows)
            {
                sb.AppendJoin(';', new[]
                {
                    c.Key, c.Test, c.Status.ToString(), c.Severity.ToString(), c.RuleId, c.Group, c.Level(),
                    c.VolumeCm3.ToString("0.##", CultureInfo.InvariantCulture), c.Verified ? "yes" : "no",
                    c.A.Id.ToString(), c.A.Category, c.A.Name, c.A.System, c.A.Document,
                    c.B.Id.ToString(), c.B.Category, c.B.Name, c.B.System, c.B.Document,
                    c.Note, c.Assignee, c.FirstSeen.ToString("s"), c.LastSeen.ToString("s"), c.Finding?.Text(),
                }.Select(Cell));
                sb.AppendLine();
            }
            File.WriteAllText(path, sb.ToString(), new global::System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return (path, rows.Count);
        }

        static string Cell(string? s)
        {
            s ??= "";
            // A leading = + - @ would be read as a formula by a spreadsheet.
            if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
            return s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
