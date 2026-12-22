using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace ClashMcp.Core;

/// <summary>Writes clashes as a BCF 2.1 archive, the open format for exchanging model issues.</summary>
public static class BcfWriter
{
    /// <summary>The issues an export is made of: one per group, or one per clash.</summary>
    public static List<List<Clash>> Topics(IReadOnlyList<Clash> clashes, bool perGroup) => perGroup
        ? clashes.GroupBy(c => c.Test + "\n" + c.Group).Select(g => g.ToList()).ToList()
        : clashes.Select(c => new List<Clash> { c }).ToList();

    /// <param name="pictures">PNG snapshot of an issue, by its position in the list.</param>
    public static void Write(string path, List<List<Clash>> topics, bool perGroup, string author, DateTime now,
        IReadOnlyDictionary<int, byte[]>? pictures = null)
    {
        if (File.Exists(path)) File.Delete(path);
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create);

        var version = new XElement("Version", new XAttribute("VersionId", "2.1"), new XElement("DetailedVersion", "2.1"));
        Add(zip, "bcf.version", version);

        for (int index = 0; index < topics.Count; index++)
        {
            List<Clash> topic = topics[index];
            Clash first = topic[0];
            byte[]? picture = pictures is not null && pictures.TryGetValue(index, out byte[]? png) ? png : null;
            // The same clash or group always gets the same topic id, so a later export updates it.
            string topicId = StableGuid("topic\n" + (perGroup ? first.Test + "\n" + first.Group : first.Key));
            string viewId = StableGuid("view\n" + topicId);
            Severity worst = topic.Max(c => c.Severity);

            string title = topic.Count == 1
                ? $"{first.A.Label()} / {first.B.Label()}"
                : $"{Anchor(first).Label()}: {topic.Count} clashes";
            var description = new StringBuilder();
            description.AppendLine($"Test: {first.Test}");
            foreach (Clash c in topic)
                description.AppendLine($"{c.Key}  {c.Severity}  {c.A.Label()} / {c.B.Label()}  {c.VolumeCm3.ToString("0.#", CultureInfo.InvariantCulture)} cm3" +
                                       (c.Verified ? "" : "  (not verified)") + (c.Finding is null ? "" : "  " + c.Finding.Text()) + (c.Note is null ? "" : "  - " + c.Note));

            var topicXml = new XElement("Topic",
                new XAttribute("Guid", topicId),
                new XAttribute("TopicType", "Clash"),
                new XAttribute("TopicStatus", topic.All(c => c.Status == ClashStatus.Resolved) ? "Closed" : "Open"),
                new XElement("Title", title),
                new XElement("Priority", worst.ToString()),
                new XElement("CreationDate", topic.Min(c => c.FirstSeen).ToString("s") + "Z"),
                new XElement("CreationAuthor", author),
                new XElement("ModifiedDate", now.ToString("s") + "Z"),
                new XElement("ModifiedAuthor", author));
            string? assignee = topic.Select(c => c.Assignee).FirstOrDefault(a => a is not null);
            if (assignee is not null) topicXml.Add(new XElement("AssignedTo", assignee));
            topicXml.Add(new XElement("Description", description.ToString().TrimEnd()));

            var viewpoints = new XElement("Viewpoints", new XAttribute("Guid", viewId), new XElement("Viewpoint", "viewpoint.bcfv"));
            if (picture is not null)
            {
                viewpoints.Add(new XElement("Snapshot", "snapshot.png"));
                using Stream stream = zip.CreateEntry(topicId + "/snapshot.png").Open();
                stream.Write(picture, 0, picture.Length);
            }
            Add(zip, topicId + "/markup.bcf", new XElement("Markup", topicXml, viewpoints));

            var selection = new XElement("Selection");
            foreach (ElementInfo e in topic.SelectMany(c => new[] { c.A, c.B }).GroupBy(e => e.Ref()).Select(g => g.First()))
            {
                var component = new XElement("Component");
                if (!string.IsNullOrEmpty(e.IfcGuid)) component.Add(new XAttribute("IfcGuid", e.IfcGuid));
                component.Add(new XElement("AuthoringToolId", e.Id));
                selection.Add(component);
            }

            double x = topic.Average(c => c.X), y = topic.Average(c => c.Y), z = topic.Average(c => c.Z);
            Add(zip, topicId + "/viewpoint.bcfv", new XElement("VisualizationInfo",
                new XAttribute("Guid", viewId),
                new XElement("Components", selection, new XElement("Visibility", new XAttribute("DefaultVisibility", "true"))),
                new XElement("PerspectiveCamera",
                    Vector("CameraViewPoint", x + 3, y - 3, z + 3),
                    Vector("CameraDirection", -0.577, 0.577, -0.577),
                    Vector("CameraUpVector", -0.408, 0.408, 0.816),
                    new XElement("FieldOfView", "60"))));
        }
    }

    static ElementInfo Anchor(Clash c) => (c.A.Document.Length == 0 ? c.A.Id.ToString() : c.A.Document + ":" + c.A.Id) == c.Group ? c.A : c.B;

    static XElement Vector(string name, double x, double y, double z) => new(name,
        new XElement("X", x.ToString("0.###", CultureInfo.InvariantCulture)),
        new XElement("Y", y.ToString("0.###", CultureInfo.InvariantCulture)),
        new XElement("Z", z.ToString("0.###", CultureInfo.InvariantCulture)));

    static string StableGuid(string seed) => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(seed)).AsSpan(0, 16)).ToString();

    static void Add(ZipArchive zip, string name, XElement root)
    {
        using Stream stream = zip.CreateEntry(name).Open();
        new XDocument(new XDeclaration("1.0", "UTF-8", null), root).Save(stream);
    }
}
