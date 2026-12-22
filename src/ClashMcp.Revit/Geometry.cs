using Autodesk.Revit.DB;

namespace ClashMcp.Revit;

/// <summary>The host model or one instance of a linked model, with the transform to host coordinates.</summary>
public sealed record ModelPart(Document Doc, Transform ToHost, string Name)
{
    public bool IsHost => Name.Length == 0;
}

/// <summary>An axis-aligned box in host coordinates, feet.</summary>
public readonly record struct Box(double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)
{
    public static readonly Box Empty = new(double.MaxValue, double.MaxValue, double.MaxValue, double.MinValue, double.MinValue, double.MinValue);

    public bool IsEmpty => MinX > MaxX;

    public bool Overlaps(Box o) =>
        MinX <= o.MaxX && MaxX >= o.MinX && MinY <= o.MaxY && MaxY >= o.MinY && MinZ <= o.MaxZ && MaxZ >= o.MinZ;

    public Box Union(Box o) => new(Math.Min(MinX, o.MinX), Math.Min(MinY, o.MinY), Math.Min(MinZ, o.MinZ),
                                   Math.Max(MaxX, o.MaxX), Math.Max(MaxY, o.MaxY), Math.Max(MaxZ, o.MaxZ));

    public Box Add(XYZ p) => Union(new Box(p.X, p.Y, p.Z, p.X, p.Y, p.Z));

    /// <summary>The middle of the volume the two boxes share.</summary>
    public XYZ SharedCentre(Box o) => new(
        (Math.Max(MinX, o.MinX) + Math.Min(MaxX, o.MaxX)) / 2,
        (Math.Max(MinY, o.MinY) + Math.Min(MaxY, o.MaxY)) / 2,
        (Math.Max(MinZ, o.MinZ) + Math.Min(MaxZ, o.MaxZ)) / 2);

    /// <summary>The box of a Revit bounding box, whose corners live in its own transform, moved by <paramref name="toHost"/>.</summary>
    public static Box Of(BoundingBoxXYZ? bb, Transform? toHost)
    {
        if (bb is null) return Empty;
        Transform t = toHost is null ? bb.Transform : toHost.Multiply(bb.Transform);
        Box box = Empty;
        XYZ min = bb.Min, max = bb.Max;
        for (int i = 0; i < 8; i++)
            box = box.Add(t.OfPoint(new XYZ((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z)));
        return box;
    }
}

/// <summary>One solid of an element, in host coordinates, with the part of the family it belongs to.</summary>
public sealed record PartSolid(Solid Solid, string? Part, Box Box, double Volume);

public static class Solids
{
    /// <summary>Below this a solid is numerical dust: about a cubic millimetre, in cubic feet.</summary>
    const double Dust = 4e-8;

    /// <summary>
    /// The solids of an element that are present in the model now. Solids hidden by a visibility
    /// parameter are not returned by Revit with these options, and light sources are dropped here.
    /// </summary>
    public static List<PartSolid> Of(ModelPart model, Element element)
    {
        var solids = new List<PartSolid>();
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false, ComputeReferences = false };
        GeometryElement? geometry;
        try { geometry = element.get_Geometry(options); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return solids; }
        if (geometry is not null) Collect(geometry, model, element, solids);
        return solids;
    }

    static void Collect(GeometryElement geometry, ModelPart model, Element element, List<PartSolid> into)
    {
        foreach (GeometryObject o in geometry)
        {
            if (o is GeometryInstance instance)
            {
                GeometryElement? inner = instance.GetInstanceGeometry();
                if (inner is not null) Collect(inner, model, element, into);
                continue;
            }
            if (o is not Solid solid) continue;
            try
            {
                if (solid.Faces.Size == 0 || solid.Volume < Dust) continue;
                string? part = PartOf(model.Doc, element, solid, out bool lightSource);
                if (lightSource) continue;
                Solid placed = model.ToHost.IsIdentity ? solid : SolidUtils.CreateTransformed(solid, model.ToHost);
                into.Add(new PartSolid(placed, part, Box.Of(placed.GetBoundingBox(), null), placed.Volume));
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                // A solid Revit cannot measure or move is skipped; the element keeps its other solids.
            }
        }
    }

    /// <summary>The subcategory the solid is drawn in, or null when it is in the category of the element itself.</summary>
    static string? PartOf(Document doc, Element element, Solid solid, out bool lightSource)
    {
        lightSource = false;
        ElementId styleId = solid.GraphicsStyleId;
        if (styleId == ElementId.InvalidElementId) return null;
        Category? category = (doc.GetElement(styleId) as GraphicsStyle)?.GraphicsStyleCategory;
        if (category is null) return null;
        if (category.Id.Value == (long)BuiltInCategory.OST_LightingFixtureSource) { lightSource = true; return null; }
        if (category.Parent is null) return null;
        if (element.Category is not null && category.Id == element.Category.Id) return null;
        return category.Name;
    }

    public sealed record Hit(double Volume, XYZ Point, string? PartA, string? PartB, bool Verified);

    /// <summary>
    /// Intersects the solids of two elements. Returns null when they do not overlap. When several
    /// pairs of solids overlap, the reported parts are those of the two bodies if they clash,
    /// otherwise of the largest overlap. When Revit cannot compute an intersection and none was
    /// found, the result is an unverified hit: it must not be dismissed silently.
    /// </summary>
    public static Hit? Intersect(IReadOnlyList<PartSolid> a, IReadOnlyList<PartSolid> b)
    {
        double total = 0, best = 0;
        bool bestIsBody = false, failed = false;
        XYZ? point = null, failedAt = null;
        string? partA = null, partB = null;
        foreach (PartSolid sa in a)
        {
            foreach (PartSolid sb in b)
            {
                if (!sa.Box.Overlaps(sb.Box)) continue;
                try
                {
                    Solid? shared = BooleanOperationsUtils.ExecuteBooleanOperation(sa.Solid, sb.Solid, BooleanOperationsType.Intersect);
                    double volume = shared is null ? 0 : shared.Volume;
                    if (volume < Dust) continue;
                    total += volume;
                    bool body = sa.Part is null && sb.Part is null;
                    if (point is null || (body && !bestIsBody) || (body == bestIsBody && volume > best))
                    {
                        point = shared!.ComputeCentroid();
                        partA = sa.Part;
                        partB = sb.Part;
                        best = volume;
                        bestIsBody = body;
                    }
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    failed = true;
                    failedAt ??= sa.Box.SharedCentre(sb.Box);
                }
            }
        }
        if (point is not null) return new Hit(total, point, partA, partB, true);
        return failed ? new Hit(0, failedAt!, null, null, false) : null;
    }
}
