using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace CadDrawingNumber;

internal static class BeamPolylineGeometry
{
    internal static bool IsPolyline(Entity entity) =>
        entity is Polyline || entity is Polyline2d p2 && p2.PolyType == Poly2dType.SimplePoly ||
        entity is Polyline3d p3 && p3.PolyType == Poly3dType.SimplePoly;

    internal static Entity ResolvePickedEntity(Transaction transaction, Entity entity)
    {
        // Native nested picking may return a legacy polyline vertex, whose
        // owner carries the actual geometry and layer.
        if ((entity is Vertex2d || entity is PolylineVertex3d) &&
            transaction.GetObject(entity.OwnerId, OpenMode.ForRead) is Entity owner && IsPolyline(owner))
            return owner;
        return entity;
    }

    internal static bool Read(Entity entity, Transaction transaction,
        out List<Point3d> points, out List<double> bulges, out bool closed)
    {
        points = new List<Point3d>(); bulges = new List<double>(); closed = false;
        if (entity is Polyline path)
        {
            closed = path.Closed;
            for (int i = 0; i < path.NumberOfVertices; i++)
            { points.Add(path.GetPoint3dAt(i)); bulges.Add(path.GetBulgeAt(i)); }
        }
        else if (entity is Polyline2d legacy && legacy.PolyType == Poly2dType.SimplePoly)
        {
            closed = legacy.Closed;
            foreach (ObjectId id in legacy)
                if (transaction.GetObject(id, OpenMode.ForRead) is Vertex2d vertex)
                {
                    // Vertex2d.Position is OCS; VertexPosition includes the
                    // parent's elevation and normal and returns block-space WCS.
                    points.Add(legacy.VertexPosition(vertex));
                    bulges.Add(vertex.Bulge);
                }
        }
        else if (entity is Polyline3d spatial && spatial.PolyType == Poly3dType.SimplePoly)
        {
            closed = spatial.Closed;
            foreach (ObjectId id in spatial)
                if (transaction.GetObject(id, OpenMode.ForRead) is PolylineVertex3d vertex)
                { points.Add(vertex.Position); bulges.Add(0); }
        }
        return points.Count >= 2;
    }

    internal static bool IsStraight(IList<double> bulges)
    {
        foreach (double bulge in bulges)
            if (Math.Abs(bulge) > 1e-10) return false;
        return true;
    }
}
