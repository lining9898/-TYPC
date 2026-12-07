using System;
using System.Collections.Generic;

namespace CadDrawingNumber;

internal readonly struct AnnotationBox
{
    internal readonly double MinX, MinY, MaxX, MaxY;

    internal AnnotationBox(double minX, double minY, double maxX, double maxY)
    {
        MinX = Math.Min(minX, maxX); MinY = Math.Min(minY, maxY);
        MaxX = Math.Max(minX, maxX); MaxY = Math.Max(minY, maxY);
    }

    internal double Distance(double x, double y)
    {
        double dx = Math.Max(0, Math.Max(MinX - x, x - MaxX));
        double dy = Math.Max(0, Math.Max(MinY - y, y - MaxY));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    internal double Distance(BeamEdge line)
    {
        double endX = line.X + line.U * line.Length, endY = line.Y + line.V * line.Length;
        double first = 0, last = line.Length;
        if (Clip(line.X, line.U, MinX, MaxX, ref first, ref last) &&
            Clip(line.Y, line.V, MinY, MaxY, ref first, ref last))
            return 0;
        double distance = Math.Min(Distance(line.X, line.Y), Distance(endX, endY));
        distance = Math.Min(distance, CornerDistance(line, MinX, MinY));
        distance = Math.Min(distance, CornerDistance(line, MinX, MaxY));
        distance = Math.Min(distance, CornerDistance(line, MaxX, MinY));
        return Math.Min(distance, CornerDistance(line, MaxX, MaxY));
    }

    private static double CornerDistance(BeamEdge line, double x, double y)
    {
        double station = Math.Max(0, Math.Min(line.Length, (x - line.X) * line.U + (y - line.Y) * line.V));
        double dx = x - line.X - station * line.U, dy = y - line.Y - station * line.V;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static bool Clip(double origin, double direction, double low, double high, ref double first, ref double last)
    {
        if (Math.Abs(direction) < 1e-10)
            return origin >= low && origin <= high;
        double a = (low - origin) / direction, b = (high - origin) / direction;
        first = Math.Max(first, Math.Min(a, b));
        last = Math.Min(last, Math.Max(a, b));
        return first <= last;
    }
}

internal sealed class BeamLeaderPath
{
    internal readonly List<BeamEdge> Segments = new List<BeamEdge>();
    internal readonly double Length;
    internal readonly bool FirstIsAnchor;

    internal BeamLeaderPath(IEnumerable<BeamEdge> segments, bool firstIsAnchor = false)
    {
        FirstIsAnchor = firstIsAnchor;
        foreach (var segment in segments)
            if (segment.Length > 0.001)
            {
                Segments.Add(segment);
                Length += segment.Length;
            }
    }
}

internal static class LeaderWidth
{
    // Plain central-callout strokes follow the same text/beam orientation
    // assumption as PlanWidth.Locate. Native MLeader arrows use the separate
    // direction-independent anchor path in BeamSectionCommands.
    internal static WidthResult Locate(IList<BeamEdge> edges, IList<BeamLeaderPath> leaders,
        AnnotationBox text, double ux, double uy, double textHeight, double maxWidth)
    {
        if (!(textHeight > 0))
            return new WidthResult(WidthStatus.NoPair);
        var aligned = new List<BeamEdge>();
        foreach (var edge in edges)
            if (Math.Abs(edge.U * uy - edge.V * ux) <= 0.087155743) // 5 degrees
                aligned.Add(edge);

        double near = 0.8 * textHeight;
        WidthResult? found = null;
        foreach (var path in leaders)
        {
            if (path.Segments.Count == 0 || path.Length < near || path.Length > 12 * textHeight)
                continue;
            bool close = false;
            foreach (var segment in path.Segments)
                if (text.Distance(segment) <= near)
                {
                    close = true;
                    break;
                }
            if (!close)
                continue;
            var line = path.Segments[0];
            var tail = path.Segments[path.Segments.Count - 1];
            double endX = tail.X + tail.U * tail.Length, endY = tail.Y + tail.V * tail.Length;
            bool headNear = text.Distance(line.X, line.Y) <= near;
            bool tailNear = text.Distance(endX, endY) <= near;
            if (!path.FirstIsAnchor && headNear && tailNear)
                continue;

            // A multi-row callout can lie alongside the MIDDLE of the stroke.
            // In that case inspect both ends, accepting only one beam pair.
            for (int end = 0; end < 2; end++)
            {
                if (path.FirstIsAnchor ? end != 0 : (end == 0 && headNear) || (end == 1 && tailNear))
                    continue;
                double x = end == 0 ? line.X : endX, y = end == 0 ? line.Y : endY;
                WidthResult candidate = PlanWidth.Check(path.FirstIsAnchor ? edges : aligned, x, y, maxWidth);
                if (candidate.Status == WidthStatus.Ambiguous)
                    return candidate;
                if (candidate.Status != WidthStatus.Measured)
                    continue;
                if (found != null && !SameEdges(found, candidate))
                    return new WidthResult(WidthStatus.Ambiguous);
                found = candidate;
            }
        }
        return found ?? new WidthResult(WidthStatus.NoPair);
    }

    private static bool SameEdges(WidthResult a, WidthResult b) =>
        a.First != null && a.Second != null &&
        (a.First == b.First && a.Second == b.Second || a.First == b.Second && a.Second == b.First);
}
