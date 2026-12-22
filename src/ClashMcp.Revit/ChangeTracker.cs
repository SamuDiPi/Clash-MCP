using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;

namespace ClashMcp.Revit;

/// <summary>
/// Remembers which elements of each open model changed, so that a test can check again only
/// those. It lives as long as the Revit session: after a restart the first run is a full one.
/// Changes inside linked models are not seen.
/// </summary>
public sealed class ChangeTracker
{
    readonly object _lock = new();
    long _clock;
    // model -> element id -> moment of its last change
    readonly Dictionary<string, Dictionary<long, long>> _changes = new(StringComparer.OrdinalIgnoreCase);
    // (model, test) -> moment of its last full search
    readonly Dictionary<(string, string), long> _baselines = new();

    static string KeyOf(Document doc) => string.IsNullOrEmpty(doc.PathName) ? "title:" + doc.Title : doc.PathName;

    public void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        Document doc = e.GetDocument();
        lock (_lock)
        {
            if (!_changes.TryGetValue(KeyOf(doc), out Dictionary<long, long>? ids)) _changes[KeyOf(doc)] = ids = new Dictionary<long, long>();
            long now = ++_clock;
            foreach (ElementId id in e.GetAddedElementIds()) ids[id.Value] = now;
            foreach (ElementId id in e.GetModifiedElementIds()) ids[id.Value] = now;
            foreach (ElementId id in e.GetDeletedElementIds()) ids[id.Value] = now;
        }
    }

    /// <summary>The moment to remember before a full search starts.</summary>
    public long Now() { lock (_lock) return _clock; }

    public void FullSearchDone(Document doc, string test, long startedAt)
    {
        lock (_lock) _baselines[(KeyOf(doc), test)] = startedAt;
    }

    /// <summary>The ids changed since the last full search of the test, or null when there was none in this session.</summary>
    public HashSet<long>? ChangedSince(Document doc, string test)
    {
        lock (_lock)
        {
            if (!_baselines.TryGetValue((KeyOf(doc), test), out long baseline)) return null;
            var changed = new HashSet<long>();
            if (_changes.TryGetValue(KeyOf(doc), out Dictionary<long, long>? ids))
                foreach ((long id, long at) in ids)
                    if (at > baseline) changed.Add(id);
            return changed;
        }
    }
}
