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

    public Box Shift(double dx, double dy, double dz) =>
        IsEmpty ? this : new(MinX + dx, MinY + dy, MinZ + dz, MaxX + dx, MaxY + dy, MaxZ + dz);

    public Box Grow(double by) => IsEmpty ? this : new(MinX - by, MinY - by, MinZ - by, MaxX + by, MaxY + by, MaxZ + by);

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
    public const double Dust = 4e-8;

    /// <summary>The name of the part a clearance zone is reported as.</summary>
    public const string ClearancePart = "clearance";

    /// <summary>
    /// The solids of an element that are present in the model now. Solids hidden by a visibility
    /// parameter are not returned by Revit with these options, and light sources are dropped here.
    /// <paramref name="switches"/>, when given, recognises the solids a yes/no parameter shows and hides.
    /// </summary>
    public static List<PartSolid> Of(ModelPart model, Element element, FamilySwitches? switches = null)
    {
        var solids = new List<PartSolid>();
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false, ComputeReferences = false };
        GeometryElement? geometry;
        try { geometry = element.get_Geometry(options); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return solids; }
        if (geometry is not null) Collect(geometry, model, element, switches, solids);
        return solids;
    }

    static void Collect(GeometryElement geometry, ModelPart model, Element element, FamilySwitches? switches, List<PartSolid> into)
    {
        foreach (GeometryObject o in geometry)
        {
            if (o is GeometryInstance instance)
            {
                GeometryElement? inner = instance.GetInstanceGeometry();
                if (inner is not null) Collect(inner, model, element, switches, into);
                continue;
            }
            if (o is not Solid solid) continue;
            try
            {
                if (solid.Faces.Size == 0 || solid.Volume < Dust) continue;
                string? part = PartOf(model.Doc, element, solid, out bool lightSource);
                if (lightSource) continue;
                string? parameter = switches?.ParameterOf(model.Doc, element, solid);
                if (parameter is not null) part = ClashMcp.Core.RuleEngine.ParamPrefix + parameter;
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

    /// <summary>
    /// The free space that must stay in front of an element: a box as wide and as tall as the body,
    /// starting at its front face and <paramref name="depth"/> feet deep, in the direction the
    /// element faces. Null when the element has no horizontal facing direction.
    /// </summary>
    public static PartSolid? ClearanceZone(ModelPart model, Element element, IReadOnlyList<PartSolid> body, double depth)
    {
        if (element is not FamilyInstance instance || body.Count == 0) return null;
        try
        {
            XYZ facing = model.ToHost.OfVector(instance.FacingOrientation);
            XYZ up = XYZ.BasisZ;
            if (Math.Abs(facing.DotProduct(up)) > 0.01) return null; // faces up or down: no "front" on the floor plan
            facing = new XYZ(facing.X, facing.Y, 0).Normalize();
            XYZ side = up.CrossProduct(facing);

            double minF = double.MaxValue, maxF = double.MinValue, minS = double.MaxValue, maxS = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            foreach (PartSolid s in body.Where(s => s.Part is null))
            {
                foreach (Edge edge in s.Solid.Edges)
                {
                    foreach (XYZ p in edge.Tessellate())
                    {
                        double f = p.DotProduct(facing), d = p.DotProduct(side);
                        minF = Math.Min(minF, f); maxF = Math.Max(maxF, f);
                        minS = Math.Min(minS, d); maxS = Math.Max(maxS, d);
                        minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z);
                    }
                }
            }
            if (maxF < minF || maxS - minS < 1e-6 || maxZ - minZ < 1e-6) return null;

            XYZ At(double s, double z) => facing.Multiply(maxF).Add(side.Multiply(s)).Add(up.Multiply(z));
            XYZ a = At(minS, minZ), b = At(maxS, minZ), c = At(maxS, maxZ), d2 = At(minS, maxZ);
            CurveLoop face = CurveLoop.Create(new List<Curve>
            {
                Line.CreateBound(a, b), Line.CreateBound(b, c), Line.CreateBound(c, d2), Line.CreateBound(d2, a),
            });
            Solid zone = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { face }, facing, depth);
            return new PartSolid(zone, ClearancePart, Box.Of(zone.GetBoundingBox(), null), zone.Volume);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }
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
